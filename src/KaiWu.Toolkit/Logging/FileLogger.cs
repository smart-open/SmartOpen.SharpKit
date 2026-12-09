using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Globalization;
using System.Threading.Channels;
using KaiWu.Toolkit.Tracing;

namespace KaiWu.Toolkit.Logging
{
/// <summary>日志级别。</summary>
public enum LogLevel
{
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3
}

/// <summary>
/// 异步文件日志：Channel 队列 + 单后台写入线程，调用方写日志零阻塞。
/// 按天分文件（前缀_yyyy-MM-dd.log），自动附带当前 traceId，支持保留天数清理。
/// 关闭语义：DisposeAsync 先完成入队，后台线程把存量日志全部落盘后退出（幂等）。
/// </summary>
public sealed class FileLogger : IDisposable, IAsyncDisposable
{
    private readonly Channel<LogEntry> _channel;
    private readonly Task _writer;
    private readonly string _directory;
    private readonly string _filePrefix;
    private readonly int _retentionDays;
    private int _disposed;

    /// <summary>创建文件日志器并启动后台写入线程。</summary>
    /// <param name="logDirectory">日志目录（不存在自动创建）。</param>
    /// <param name="filePrefix">文件名前缀（默认 "log"）。</param>
    /// <param name="retentionDays">保留天数，超期日志文件启动时删除；0 表示不清理。</param>
    /// <param name="maxPendingEntries">
    /// 队列积压上限（防慢盘/日志风暴下内存无上限增长）；null = 无界（默认，保证任何日志都不丢）。
    /// 工控机机械盘/杀毒扫描环境建议设置（如 50_000），满后新日志静默丢弃，可用 <see cref="DroppedCount"/> 观测。
    /// </param>
    public FileLogger(string logDirectory, string filePrefix = "log", int retentionDays = 30, int? maxPendingEntries = null)
    {
        if (string.IsNullOrWhiteSpace(logDirectory)) throw new ArgumentException("参数不能为空或空白。", nameof(logDirectory));
        Directory.CreateDirectory(logDirectory);
        _directory = logDirectory;
        _filePrefix = filePrefix;
        _retentionDays = retentionDays;
        _channel = maxPendingEntries is int cap && cap > 0
            ? Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(cap) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait })
            : Channel.CreateUnbounded<LogEntry>(new UnboundedChannelOptions { SingleReader = true });
        _writer = Task.Run(WriteLoopAsync);
        CleanupOldFiles();
    }

    /// <summary>记录调试信息。</summary>
    public void Debug(string message) => Write(LogLevel.Debug, message);
    /// <summary>记录一般信息。</summary>
    public void Info(string message) => Write(LogLevel.Info, message);
    /// <summary>记录警告。</summary>
    public void Warn(string message) => Write(LogLevel.Warn, message);
    /// <summary>记录错误。</summary>
    public void Error(string message) => Write(LogLevel.Error, message);

    /// <summary>记录错误（自动附加异常类型、消息与堆栈）。</summary>
    public void Error(string message, Exception exception)
    {
        if (exception is null) throw new ArgumentNullException(nameof(exception));
        Write(LogLevel.Error, $"{message} | {exception.GetType().Name}: {exception.Message}{Environment.NewLine}{exception.StackTrace}");
    }

    /// <summary>
    /// 等待队列中存量日志全部落盘（超时返回 false）。
    /// 已关闭（Dispose 后）且写线程已排完存量时返回 true；关闭但写线程仍在排空时返回 false（与超时同义）。
    /// </summary>
    public bool Flush(int timeoutMs = 3000)
    {
        var ack = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_channel.Writer.TryWrite(new LogEntry(DateTime.Now, LogLevel.Debug, null, string.Empty) { Ack = ack }))
            return _writer.IsCompleted && !_writer.IsFaulted; // 关闭且写线程正常排完才算"已落盘"（faulted = 落盘失败）

        return ack.Task.Wait(timeoutMs);
    }

    /// <summary>当前队列中待落盘的日志条数（监控积压用；持续增长说明磁盘写入跟不上）。
    /// 注意：net48 BCL 包的无界通道不支持 Reader.Count，故自行维护计数。</summary>
    public int PendingCount => (int)Volatile.Read(ref _pending);

    /// <summary>有界模式下因队列已满而被丢弃的日志条数（无界模式恒为 0；Dispose 后的调用不计入）。</summary>
    public long DroppedCount => Interlocked.Read(ref _dropped);

    /// <summary>磁盘写入失败被丢弃的日志条数（磁盘满/文件被独占等；与 <see cref="DroppedCount"/> 的队列丢弃相互独立）。</summary>
    public long WriteFailedCount => Interlocked.Read(ref _writeFailed);

    private long _dropped;
    private long _writeFailed; // 磁盘写入失败丢弃条数
    private long _pending; // 队列中待落盘条数（入队 +1 / 出队 -1；net48 无界通道不支持 Reader.Count）

    private void Write(LogLevel level, string message)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return; // 已关闭：静默忽略（应用关闭阶段遗落的日志调用很常见），不污染 DroppedCount
        if (_channel.Writer.TryWrite(new LogEntry(DateTime.Now, level, TraceContext.TraceId, message)))
        {
            Interlocked.Increment(ref _pending);
            return;
        }
        // 有界模式满时到达此处（Wait 模式 TryWrite 返回 false；无界模式不会）：丢弃新日志并计数供监控
        Interlocked.Increment(ref _dropped);
    }

    private async Task WriteLoopAsync()
    {
        StreamWriter? writer = null;
        var currentDate = DateTime.MinValue;
        try
        {
            // 不带取消令牌：TryComplete 后循环把存量排空再自然结束，保证关闭时不丢日志。
            // net48 的 ChannelReader 无 ReadAllAsync（netstandard2.1 独有），改 WaitToReadAsync + TryRead
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_channel.Reader.TryRead(out var entry))
                {
                    Interlocked.Decrement(ref _pending);
                    try
                    {
                        if (entry.Ack is null) // Flush 哨兵不落盘（避免空行垃圾），仅用于确认位置
                        {
                            var date = entry.Time.Date;
                            if (writer is null || date != currentDate) // 按天滚动文件
                            {
                                await FlushWriterAsync(writer).ConfigureAwait(false);
                                currentDate = date;
                                writer = new StreamWriter(
                                    Path.Combine(_directory, $"{_filePrefix}_{date:yyyy-MM-dd}.log"),
                                    append: true, Encoding.UTF8);
                            }

                            await writer.WriteLineAsync(Format(entry)).ConfigureAwait(false);
                            await writer.FlushAsync().ConfigureAwait(false);
                        }
                    }
                    catch
                    {
                        // 单条写入失败（文件被独占/磁盘满等）不得杀死写循环：丢弃该条、重建 writer 后继续。
                        // 二次清理本身也可能抛（流已坏/磁盘持续满），必须兜住，否则写循环死亡、Channel 无限堆积。
                        Interlocked.Increment(ref _writeFailed); // 可观测：静默丢日志恰恰是现场最需暴露的故障
                        try { await FlushWriterAsync(writer).ConfigureAwait(false); } catch { }
                        writer = null;
                        currentDate = DateTime.MinValue;
                    }
                    finally
                    {
                        entry.Ack?.TrySetResult(null); // Flush 哨兵确认（无论该条是否写入成功）
                    }
                }
            }
        }
        finally
        {
            await FlushWriterAsync(writer).ConfigureAwait(false);
        }
    }

    private static async Task FlushWriterAsync(StreamWriter? writer)
    {
        if (writer is null)
            return;
        try
        {
            await writer.FlushAsync().ConfigureAwait(false);
            writer.Dispose(); // Flush 抛异常也必须释放句柄（finally 语义：防句柄泄漏靠 GC 终结）
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    private static string Format(LogEntry e)
    {
        var tid = e.TraceId is null
            ? string.Empty
            : $"[tid:{(e.TraceId.Length > 8 ? e.TraceId.Substring(0, 8) : e.TraceId).ToUpperInvariant()}]";
        return $"[{e.Time:yyyy-MM-dd HH:mm:ss.fff}][{e.Level.ToString().ToUpperInvariant()}]{tid} {e.Message}";
    }

    private void CleanupOldFiles()
    {
        if (_retentionDays <= 0)
            return;
        try
        {
            var cutoff = DateTime.Now.AddDays(-_retentionDays).Date;
            foreach (var file in Directory.GetFiles(_directory, $"{_filePrefix}_*.log"))
            {
                // 按文件名中的日期判断过期（而非最后写入时间，避免备份/编辑器触碰 mtime 导致漏删）；
                // 文件名不符合 `{prefix}_yyyy-MM-dd.log` 格式的一律跳过不删。
                var name = Path.GetFileNameWithoutExtension(file);
                var datePart = name.Length == _filePrefix.Length + 1 + 10
                    ? name.Substring(_filePrefix.Length + 1)
                    : null;
                if (datePart is null || !DateTime.TryParseExact(datePart, "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var fileDate))
                    continue;

                if (fileDate.Date < cutoff)
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch
                    {
                        // 单个文件被占用/删除失败不中止整批清理（外层 catch 只兜目录级异常）
                    }
                }
            }
        }
        catch
        {
            // 清理失败不影响日志功能。
        }
    }

    /// <summary>
    /// 同步关闭（幂等）：阻塞等待存量日志落盘。
    /// <para>警告：不要在 UI 线程调用（请 await <see cref="DisposeAsync"/>；同步阻塞会挂起 UI 消息泵）。</para>
    /// </summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>异步关闭：完成入队后等待后台线程把存量日志全部落盘再退出（幂等，重复调用安全）。</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _channel.Writer.TryComplete(); // 只完成入队、不取消，循环排空存量后自然结束

        try
        {
            await _writer.ConfigureAwait(false);
        }
        catch
        {
            // 兜底：写入循环的异常不应阻止 Dispose 完成。
        }
    }

    private sealed class LogEntry
    {
        public LogEntry(DateTime time, LogLevel level, string? traceId, string message)
        {
            Time = time;
            Level = level;
            TraceId = traceId;
            Message = message;
        }

        public DateTime Time { get; }
        public LogLevel Level { get; }
        public string? TraceId { get; }
        public string Message { get; }

        /// <summary>非空时为 Flush 哨兵：该条处理完毕（无论成败）后确认落盘位置。</summary>
        public TaskCompletionSource<object?>? Ack { get; set; }
    }
}
}
