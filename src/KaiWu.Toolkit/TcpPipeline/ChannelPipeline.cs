using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 处理器管线（类似 Netty 的 ChannelPipeline）：按 AddFirst/AddLast 组织处理器链，
/// 入站消息头→尾流动、出站消息尾→头流动，任一处理器不转发即视为消费（截断）。
/// <para>
/// 传播语义：入站链上 <see cref="IChannelHandler.OnReadAsync"/> 通过
/// <see cref="IHandlerContext.FireNextAsync"/> 显式转发（每转发一次即处理一帧，可粘包拆出多帧）；
/// 出站链上 <see cref="IChannelHandler.OnWriteAsync"/> 通过
/// <see cref="IHandlerContext.FireWriteNextAsync"/> 显式转发，到达管线头时交给传输层写出
/// （消息必须为 byte[]）。入站链异常从出错处理器的下一个起向尾方向找
/// <see cref="IChannelHandler.OnExceptionAsync"/> 处理，无人处理则触发 <see cref="UnhandledException"/>。</para>
/// <para>
/// 线程约定：处理器应在建连前配置完毕（连接期间修改管线属未定义行为）；
/// 每次触发内部做快照，遍历期间增删处理器不会使遍历失效。</para>
/// </summary>
public sealed class ChannelPipeline
{
    private readonly object _sync = new object();
    private readonly List<Entry> _entries = new List<Entry>();
    private Func<object, CancellationToken, Task> _headWriter;

    /// <summary>入站链上所有处理器都未处理的异常（兜底出口）；挂接日志/告警在此。</summary>
    public event EventHandler<Exception>? UnhandledException;

    /// <summary>
    /// 构造管线。
    /// </summary>
    /// <param name="headWriter">管线头写出委托（收到 byte[] 时写出）；
    /// 由 <see cref="KwTcpClient"/> 在构造时挂接，纯管线测试/回放可传入捕获委托。</param>
    public ChannelPipeline(Func<object, CancellationToken, Task>? headWriter = null)
    {
        _headWriter = headWriter ?? RejectHeadWrite;
    }

    /// <summary>在头部（最靠近传输层）添加处理器（解码器一般放头部）。</summary>
    /// <param name="name">处理器注册名（用于 <see cref="IHandlerContext.HandlerName"/> 与日志定位）。</param>
    /// <param name="handler">处理器实例。</param>
    public ChannelPipeline AddFirst(string name, IChannelHandler handler)
    {
        lock (_sync)
        {
            ValidateAdd(name, handler);
            _entries.Insert(0, new Entry(this, name, handler));
        }
        return this;
    }

    /// <summary>在尾部（最靠近业务）添加处理器（业务消费/编码器一般放尾部方向）。</summary>
    public ChannelPipeline AddLast(string name, IChannelHandler handler)
    {
        lock (_sync)
        {
            ValidateAdd(name, handler);
            _entries.Add(new Entry(this, name, handler));
        }
        return this;
    }

    /// <summary>当前处理器注册名列表（快照，按头→尾顺序）。</summary>
    public IReadOnlyList<string> HandlerNames
    {
        get
        {
            lock (_sync)
            {
                var names = new List<string>(_entries.Count);
                for (var i = 0; i < _entries.Count; i++) names.Add(_entries[i].Name);
                return names;
            }
        }
    }

    /// <summary>挂接/更换管线头写出委托（由 <see cref="KwTcpClient"/> 调用；一个管线只服务一个客户端）。</summary>
    public void SetHeadWriter(Func<object, CancellationToken, Task> headWriter)
    {
        if (headWriter is null) throw new ArgumentNullException(nameof(headWriter));
        _headWriter = headWriter;
    }

    /// <summary>
    /// 入站触发：把消息从管线头开始向尾方向传播。初始消息应为 byte[] 原始接收块；
    /// 亦可用于测试/回放手动注入任意形态的消息。
    /// </summary>
    public Task FireInboundAsync(object message)
    {
        if (message is null) throw new ArgumentNullException(nameof(message));
        return FireInboundFromAsync(0, message);
    }

    /// <summary>连接建立：对全部处理器头→尾各调一次 <see cref="IChannelHandler.OnChannelActiveAsync"/>。</summary>
    public async Task FireChannelActiveAsync()
    {
        foreach (var entry in Snapshot())
        {
            try
            {
                await entry.Handler.OnChannelActiveAsync(entry.Context).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                UnhandledException?.Invoke(this, ex);
            }
        }
    }

    /// <summary>连接断开：对全部处理器头→尾各调一次 <see cref="IChannelHandler.OnChannelInactiveAsync"/>（仅一次）。</summary>
    public async Task FireChannelInactiveAsync()
    {
        foreach (var entry in Snapshot())
        {
            try
            {
                await entry.Handler.OnChannelInactiveAsync(entry.Context).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                UnhandledException?.Invoke(this, ex);
            }
        }
    }

    /// <summary>出站触发：把消息从管线尾开始向头方向传播（尾为最后一个 AddLast 的处理器）。</summary>
    public Task SendOutboundAsync(object message)
    {
        if (message is null) throw new ArgumentNullException(nameof(message));
        int lastIndex;
        lock (_sync)
        {
            // 锁内只取瞬时快照（尾部下标），出站链在锁外执行——禁止持锁等待用户处理器
            lastIndex = _entries.Count - 1;
        }
        return SendOutboundFromAsync(lastIndex, message);
    }

    /// <summary>触发兜底异常事件（<see cref="KwTcpClient"/> 接收循环非正常退出时调用；管线内部传播链走完后无人处理也会触发）。</summary>
    public void RaiseUnhandledException(Exception exception)
    {
        if (exception is null) throw new ArgumentNullException(nameof(exception));
        UnhandledException?.Invoke(this, exception);
    }

    internal Task FireInboundFromAsync(int index, object message)
    {
        if (index < 0) return Task.CompletedTask;
        var entries = Snapshot();
        if (index >= entries.Length) return Task.CompletedTask; // 越过尾：无下游消费者，丢弃（Netty 尾部语义）

        var entry = entries[index];
        return RunInboundEntryAsync(entries, index, entry, message);
    }

    private async Task RunInboundEntryAsync(Entry[] entries, int index, Entry entry, object message)
    {
        try
        {
            await entry.Handler.OnReadAsync(entry.Context, message).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await NotifyExceptionAsync(entries, index + 1, ex).ConfigureAwait(false);
        }
    }

    private async Task NotifyExceptionAsync(Entry[] entries, int index, Exception exception)
    {
        for (var i = Math.Max(index, 0); i < entries.Length; i++)
        {
            try
            {
                // 正常返回 = 已处理（传播终止）；抛出异常 = 继续向尾方向传播
                await entries[i].Handler.OnExceptionAsync(entries[i].Context, exception).ConfigureAwait(false);
                return;
            }
            catch
            {
                // 传播链上的处理器自身异常忽略，继续向尾传播
            }
        }
        UnhandledException?.Invoke(this, exception);
    }

    private async Task SendOutboundFromAsync(int index, object message)
    {
        if (index < 0)
        {
            // 到达管线头：交给传输层写出（此时消息必须为 byte[]，由头写出委托校验）
            await _headWriter(message, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var entries = Snapshot();
        if (index >= entries.Length) index = entries.Length - 1;
        var entry = entries[index];
        await entry.Handler.OnWriteAsync(entry.Context, message).ConfigureAwait(false);
        // 不转发即消费（截断）
    }

    private Entry[] Snapshot()
    {
        lock (_sync)
        {
            return _entries.ToArray();
        }
    }

    private int IndexOf(Entry entry)
    {
        lock (_sync)
        {
            return _entries.IndexOf(entry);
        }
    }

    private void ValidateAdd(string name, IChannelHandler handler)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("处理器注册名不能为空。", nameof(name));
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        for (var i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].Name, name, StringComparison.Ordinal))
                throw new ArgumentException($"处理器注册名重复：{name}。", nameof(name));
            if (ReferenceEquals(_entries[i].Handler, handler))
                throw new ArgumentException($"同一处理器实例不可重复添加（{name}）。解码类插件有内部缓冲，一个客户端实例必须独享一套处理器实例。", nameof(handler));
        }
    }

    private static Task RejectHeadWrite(object message, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("管线未挂接传输通道：请经 KwTcpClient 使用，或构造时传入 headWriter（测试/回放用）。");
    }

    private sealed class Entry
    {
        public Entry(ChannelPipeline pipeline, string name, IChannelHandler handler)
        {
            Pipeline = pipeline;
            Name = name;
            Handler = handler;
            Context = new ChannelHandlerContext(this);
        }

        public ChannelPipeline Pipeline { get; }
        public string Name { get; }
        public IChannelHandler Handler { get; }
        public ChannelHandlerContext Context { get; }
    }

    private sealed class ChannelHandlerContext : IHandlerContext
    {
        private readonly Entry _entry;

        public ChannelHandlerContext(Entry entry)
        {
            _entry = entry;
        }

        private ChannelPipeline Pipeline => _entry.Pipeline;

        public string HandlerName => _entry.Name;

        public Task FireNextAsync(object message)
        {
            if (message is null) throw new ArgumentNullException(nameof(message));
            int next = Pipeline.IndexOf(_entry) + 1;
            if (next <= 0)
                return Task.CompletedTask; // 处理器已被移出管线：按"已消费"截断，避免从管线头重放造成二次缓冲
            return Pipeline.FireInboundFromAsync(next, message);
        }

        public Task FireWriteNextAsync(object message)
        {
            if (message is null) throw new ArgumentNullException(nameof(message));
            int prev = Pipeline.IndexOf(_entry) - 1;
            if (prev < -1)
                return Task.CompletedTask; // 处理器已被移出管线：按"已消费"截断，避免越过中间编码器直达管线头
            return Pipeline.SendOutboundFromAsync(prev, message);
        }
    }
}
}
