using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Xml.Serialization;

namespace KaiWu.Toolkit.IO
{
/// <summary>
/// 配置管理器：加载/保存 JSON（或 .xml），<see cref="FileSystemWatcher"/> 监听配置文件变更
/// （300ms 防抖，含 Renamed——原子替换式保存如 VS Code/git checkout 也能触发）并触发 <see cref="Updated"/> 事件。
/// <para>自身 <see cref="Save"/> 引发的文件事件会被抑制（约 1 秒窗口），避免 Save/SaveAndNotify 双通知。</para>
/// </summary>
/// <typeparam name="T">配置模型（需要有公共无参构造与可读写属性）。</typeparam>
/// <remarks><see cref="GetShared"/> 返回的共享实例**不应 Dispose**（其他持有者会拿到已停摆实例）；
/// 需要独立生命周期请直接构造独立实例。</remarks>
public sealed class ConfigManager<T> : IDisposable where T : class, new()
{
    private static readonly ConcurrentDictionary<string, Lazy<ConfigManager<T>>> Shared = new ConcurrentDictionary<string, Lazy<ConfigManager<T>>>();

    private readonly object _gate = new object();
    private readonly FileSystemWatcher? _watcher;
    private readonly object _timerLock = new object();
    private System.Threading.Timer? _reloadTimer;
    private (long LastWriteUtcTicks, long Length)? _lastSelfWrite; // 自身 Save 写入的文件指纹
    private int _disposed;

    /// <summary>当前配置对象（构造时文件缺失/损坏为默认实例；运行期 Reload 解析失败时**保留旧值**，防止用户配置被默认值覆盖）。</summary>
    public T Config { get; private set; }

    /// <summary>最近一次 Save/Reload 失败的异常（成功时为 null），便于诊断配置文件问题。</summary>
    public Exception? LastError { get; private set; }

    /// <summary>配置文件完整路径。</summary>
    public string FilePath { get; }

    /// <summary>配置重载后触发（文件被外部修改，或手动调用 <see cref="Reload"/>）。事件回调内请勿再触发 Reload。</summary>
    public event Action<T>? Updated;

    private readonly bool _fromShared; // 标记是否由 GetShared 创建（Dispose 时决定是否移除共享注册表条目）

    /// <summary>独立实例构造（互不共享事件与监听）。多处共享同一配置请用 <see cref="GetShared"/>。</summary>
    /// <remarks>构造时文件解析失败回退默认实例并记录 <see cref="LastError"/>（与 Reload 的"保留旧值"不同：构造时无旧值可保）。</remarks>
    public ConfigManager(string filePath) : this(filePath, fromShared: false)
    {
    }

    private ConfigManager(string filePath, bool fromShared)
    {
        _fromShared = fromShared;
        FilePath = Path.GetFullPath(filePath);
        if (TryLoad(out var loaded, out var error))
            Config = loaded!;
        else
        {
            LastError = error; // 文件缺失（null）或解析失败（异常）：均回退默认实例，失败原因可诊断
            Config = new T();
        }
        _watcher = CreateWatcher();
    }

    /// <summary>
    /// 获取按文件路径共享的单例（同一路径多处使用同一实例与事件）。
    /// 注意：共享实例不可 Dispose——需要独立生命周期请用构造函数创建独立实例。
    /// </summary>
    public static ConfigManager<T> GetShared(string filePath)
    {
        var key = Path.GetFullPath(filePath);
        var lazy = Shared.GetOrAdd(key, _ => new Lazy<ConfigManager<T>>(() => new ConfigManager<T>(filePath, fromShared: true)));
        try
        {
            return lazy.Value;
        }
        catch
        {
            // Lazy(ExecutionAndPublication) 会缓存构造期异常：瞬时失败（目录未建/文件被锁）
            // 会永久化。精确移除本次失败的 lazy（key+value 对，net48 经 IDictionary 接口调用），
            // 允许下次重试。
            ((ICollection<KeyValuePair<string, Lazy<ConfigManager<T>>>>)Shared)
                .Remove(new KeyValuePair<string, Lazy<ConfigManager<T>>>(key, lazy));
            throw;
        }
    }

    /// <summary>保存配置到文件（写临时文件 + 原子替换），并更新内存中的 Config。</summary>
    public bool Save(T config)
    {
        if (config is null) throw new ArgumentNullException(nameof(config));
        lock (_gate)
        {
            try
            {
                WriteFile(config);
                Config = config;
                LastError = null;
                RecordSelfWrite(); // 记录文件指纹：抑制自身写入触发的延迟 Reload（防双通知）
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex;
                return false;
            }
        }
    }

    /// <summary>
    /// 从文件重新加载配置并触发 <see cref="Updated"/>。
    /// 文件被删除 → 回退默认实例；**文件存在但解析失败（半截 JSON/损坏）→ 保留当前 Config 不动**
    /// （防止杀毒扫描/外部程序写入途中读到半截内容，把用户真实配置重置为默认值再被 Save 覆盖），
    /// 失败原因记录到 <see cref="LastError"/>。成功重载或文件删除会清空 <see cref="LastError"/>。
    /// </summary>
    public void Reload()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                Config = new T(); // 文件被删除：回退默认（原有语义）
                LastError = null;
            }
            else
            {
                if (!TryLoad(out var loaded, out var error))
                {
                    LastError = error ?? new InvalidOperationException("配置解析失败，保留当前配置。");
                    return; // 解析失败：保留旧值，不广播错误配置
                }
                Config = loaded!;
                LastError = null;
            }
        }
        Updated?.Invoke(Config);
    }

    /// <summary>保存并立即触发 <see cref="Updated"/>（本地直接改完想广播时用）。</summary>
    public bool SaveAndNotify(T config)
    {
        if (!Save(config))
            return false;
        Updated?.Invoke(config);
        return true;
    }

    #region 读写

    /// <summary>
    /// 尝试加载配置。返回 false 时 <paramref name="error"/> 区分两种情况：
    /// null = 文件不存在（非错误）；非 null = 读取/解析异常（半截 JSON、损坏等）。
    /// </summary>
    private bool TryLoad(out T? config, out Exception? error)
    {
        config = null;
        error = null;
        try
        {
            if (!File.Exists(FilePath))
                return false; // 文件不存在：error 保持 null（非错误，回退默认）

            var text = File.ReadAllText(FilePath);
            config = IsXml
                ? (T?)new XmlSerializer(typeof(T)).Deserialize(new StringReader(text))
                : JsonSerializer.Deserialize<T>(text);
            if (config is null)
                error = new InvalidOperationException("配置反序列化结果为空（空文件或 XML 内容不匹配）。");
            return error is null;
        }
        catch (Exception ex)
        {
            error = ex; // 文件损坏/IO 异常 → 保留旧值 + 上报诊断
            return false;
        }
    }

    private void WriteFile(T config)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // 唯一临时文件名：多实例并发 Save 同一路径不互相踩踏
        var temp = $"{FilePath}.{Guid.NewGuid():N}.tmp";

        using (var writer = new StreamWriter(temp, append: false))
        {
            if (IsXml)
                new XmlSerializer(typeof(T)).Serialize(writer, config);
            else
                writer.Write(JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
        }

        try
        {
            if (File.Exists(FilePath))
                File.Replace(temp, FilePath, null); // 原子替换（.NET 2.0+）：杜绝 Delete+Move 两步间崩溃导致配置文件消失
            else
                File.Move(temp, FilePath);
        }
        catch
        {
            // 替换失败（磁盘满/被占用等）时清理残留临时文件，防止频繁失败堆积 tmp
            try { File.Delete(temp); } catch { /* 清理失败不影响原始异常上抛 */ }
            throw;
        }
    }

    private bool IsXml => Path.GetExtension(FilePath).Equals(".xml", StringComparison.OrdinalIgnoreCase);

    private void RecordSelfWrite()
    {
        try
        {
            var fi = new FileInfo(FilePath);
            _lastSelfWrite = (fi.LastWriteTimeUtc.Ticks, fi.Length);
        }
        catch
        {
            _lastSelfWrite = null;
        }
    }

    #endregion

    #region 文件监听

    private FileSystemWatcher? CreateWatcher()
    {
        try
        {
            var watcher = new FileSystemWatcher(
                Path.GetDirectoryName(FilePath)!,
                Path.GetFileName(FilePath))
            {
                // FileName 必须包含：Renamed 事件（原子替换式保存）只有带 FileName 过滤位才会触发
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime
            };
            watcher.Changed += OnFileChanged;
            watcher.Created += OnFileChanged;
            watcher.Renamed += OnFileRenamed; // 原子替换式保存（VS Code、git checkout 等"临时文件+改名"）只触发 Renamed
            watcher.Error += OnWatcherError; // 内部缓冲区溢出等错误后事件会静默丢失 → 主动对账一次
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex)
        {
            // 监听失败不影响基础读写功能，但"配置热更新永不生效"是现场常见排查点，必须留痕
            LastError = ex;
            System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit 配置文件监听创建失败（热更新降级为手动 Reload）: {ex.Message}");
            return null;
        }
    }

    private void OnFileRenamed(object? sender, RenamedEventArgs e)
    {
        if (string.Equals(e.FullPath, FilePath, StringComparison.OrdinalIgnoreCase))
            OnFileChanged(sender, e);
    }

    private void OnWatcherError(object? sender, ErrorEventArgs e)
    {
        // FSW 内部缓冲区溢出后不再抛事件，直到下一次变更才恢复：主动 Reload 对账，避免长时间失明
        if (Volatile.Read(ref _disposed) != 0)
            return;
        try
        {
            Reload();
        }
        catch (Exception ex)
        {
            LastError = ex;
        }
    }

    private void OnFileChanged(object? sender, FileSystemEventArgs e)
    {
        // 抑制自身 Save 触发的文件事件（SaveAndNotify 已即时通知，避免约 300ms 后双通知）；
        // 按文件指纹判断——只有内容仍是自己写入的那份才跳过，外部紧随其后的修改不会被误吞
        if (_lastSelfWrite != null && MatchesSelfWrite())
            return;

        // 300ms 防抖：编辑器/多进程写入常连续触发多次 Changed（加锁避免并发事件创建多个定时器）
        lock (_timerLock)
        {
            if (_disposed != 0)
                return;
            _reloadTimer?.Dispose();
            _reloadTimer = new System.Threading.Timer(_ =>
            {
                if (Volatile.Read(ref _disposed) != 0 || MatchesSelfWrite() || !File.Exists(FilePath))
                    return;
                try
                {
                    Reload();
                }
                catch (Exception ex)
                {
                    // Updated 订阅者的异常不得击穿 Timer 回调线程（未处理异常会终止进程）
                    LastError = ex;
                }
            }, null, dueTime: 300, period: Timeout.Infinite);
        }
    }

    private bool MatchesSelfWrite()
    {
        try
        {
            var fi = new FileInfo(FilePath);
            return fi.Exists && _lastSelfWrite == (fi.LastWriteTimeUtc.Ticks, fi.Length);
        }
        catch
        {
            return false;
        }
    }

    #endregion

    public void Dispose()
    {
        Interlocked.Exchange(ref _disposed, 1);
        using (var done = new ManualResetEvent(false))
        {
            System.Threading.Timer? timer;
            lock (_timerLock)
            {
                timer = _reloadTimer;
                _reloadTimer = null;
                timer?.Dispose(done);
            }
            done.WaitOne(500); // 等待在途 Reload 回调退出（限时），避免 Dispose 后 Updated 仍触发
        }
        _watcher?.Dispose();
        if (_fromShared)
            Shared.TryRemove(FilePath, out _); // 仅共享实例移除注册表条目——独立实例 Dispose 不得踢掉共享注册（否则 GetShared 会产生第二个实例，双 watcher 双广播）
    }
}
}
