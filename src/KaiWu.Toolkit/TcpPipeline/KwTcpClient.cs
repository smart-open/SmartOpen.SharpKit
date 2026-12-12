using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 管线化 TCP 设备客户端（基于 .NET 异步 IO 模型：<see cref="Socket.ReceiveAsync"/>/
/// <see cref="Socket.SendAsync"/>，底层 Windows IOCP 完成端口，收发全程不阻塞线程）。
/// <para>
/// 收发流程类似 Netty：接收循环把原始字节块（可能粘包/半包）从管线头注入，经解码插件拆包/解析后
/// 到达业务处理器；<see cref="SendAsync"/> 把业务对象从管线尾注入，经编码插件变为 byte[] 后由
/// 传输层写出。管线配置（<see cref="ChannelPipeline.AddFirst"/>/<see cref="ChannelPipeline.AddLast"/>）
/// 须在 <see cref="ConnectAsync"/> 之前完成。</para>
/// <para>
/// 线程约定：接收循环单线程顺序触发入站（无并发）；发送经内部信号量串行化（多线程可并发调用
/// <see cref="SendAsync"/>）；<see cref="Dispose"/> 为同步关闭，**禁止在 UI 线程调用**（请 await
/// <see cref="CloseAsync"/>）。连接断开（主动/对端/异常）均会触发管线 ChannelInactive 一次。</para>
/// </summary>
public sealed class KwTcpClient : IDisposable
{
    /// <summary>默认连接超时毫秒数（10000ms；0 可在调用处显式传参关闭）。</summary>
    public const int DefaultConnectTimeoutMilliseconds = 10000;

    private readonly ChannelPipeline _pipeline;
    private readonly int _receiveBufferSize;
    private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
    private readonly SemaphoreSlim _lifecycleLock = new SemaphoreSlim(1, 1); // 串行化 ConnectAsync/CloseAsync，防并发清理错代资源
    private Socket? _socket;
    private CancellationTokenSource? _closeCts;
    private Task? _receiveLoopTask;
    private volatile bool _connected;
    private volatile bool _closing; // CloseAsync 置位：用于区分"主动关闭"与"异常断开"（异常断开须告警）
    private int _disposed; // 0=未释放；Dispose 用 Interlocked 交换置 1，保证幂等（信号量释放后不可再入锁）

    /// <summary>
    /// 连接异常断开告警（未发起主动关闭时收到的 SocketException/写失败等，运维可据此区分正常下线与异常掉线）。
    /// 注意：与主动关闭存在瞬时竞态（恰在断开瞬间调 CloseAsync），可能多报或漏报一次，仅作运维参考，不作为精确断开依据。
    /// 订阅者委托自身抛出的异常会沿触发点向上传播（Active 阶段逃出 <see cref="ConnectAsync"/>、
    /// Inactive 阶段进入接收循环收尾路径），订阅者须自行 try/catch 兜底。
    /// </summary>
    public event EventHandler<Exception>? UnhandledException
    {
        add { _pipeline.UnhandledException += value; }
        remove { _pipeline.UnhandledException -= value; }
    }

    /// <summary>
    /// 构造客户端。
    /// </summary>
    /// <param name="pipeline">处理器管线（须由本客户端独享，不可跨客户端共享同一管线或处理器实例）。</param>
    /// <param name="receiveBufferSize">单次接收缓冲区大小（字节），默认 8192。</param>
    public KwTcpClient(ChannelPipeline pipeline, int receiveBufferSize = 8192)
    {
        if (pipeline is null) throw new ArgumentNullException(nameof(pipeline));
        if (receiveBufferSize < 1)
            throw new ArgumentOutOfRangeException(nameof(receiveBufferSize), receiveBufferSize, "接收缓冲区大小必须大于 0。");

        _pipeline = pipeline;
        _receiveBufferSize = receiveBufferSize;
        _pipeline.SetHeadWriter(WriteToSocketAsync);
    }

    /// <summary>是否已连接（建连成功后为 true，任何形式断开后为 false）。</summary>
    public bool IsConnected => _connected;

    /// <summary>
    /// 异步连接设备。连接在 <paramref name="connectTimeoutMilliseconds"/> 内未完成时抛
    /// <see cref="TimeoutException"/>（传 0 表示不限制，交由调用方令牌控制）；取消令牌在握手期间
    /// 生效（取消即中止连接并抛 <see cref="OperationCanceledException"/>）；连接建立后两者均不再
    /// 自动生效（断开请调 <see cref="CloseAsync"/>）。
    /// <para>
    /// 超时策略：仅连接握手有内建超时；建连后的收发为**长连接事件流，无内建读/写超时**——
    /// 空闲检测、请求-响应超时属业务语义，应由业务处理器或调用方实现（配合
    /// <see cref="SendAsync(object, CancellationToken)"/> 的令牌或自定义空闲解码插件）。</para>
    /// 断线后可直接重连（内部先等上一次接收循环退出并释放旧资源）；重连/关闭已内部串行化。**管线回调内
    /// 禁止同步阻塞调用 <see cref="Dispose"/>/<see cref="CloseAsync"/>**（如 OnChannelInactiveAsync 中同步关闭：
    /// 重连清理/关闭流程正持生命周期锁等待接收循环退出，循环又须等回调返回，同步关闭等锁即死锁；
    /// 回调内请改用异步版本或触发标志由外部线程关闭）。
    /// </summary>
    /// <param name="host">主机名或 IP 地址。</param>
    /// <param name="port">端口（1~65535）。</param>
    /// <param name="cancellationToken">连接取消令牌。</param>
    /// <param name="connectTimeoutMilliseconds">连接超时毫秒数，默认 10000；0 表示不限制。</param>
    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken = default,
        int connectTimeoutMilliseconds = DefaultConnectTimeoutMilliseconds)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("主机名/IP 不能为空。", nameof(host));
        if (port < 1 || port > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), port, "端口必须在 1~65535 之间。");
        if (connectTimeoutMilliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(connectTimeoutMilliseconds), connectTimeoutMilliseconds,
                "连接超时不能为负数（0 表示不限制）。");

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        Socket? socketToRun = null;
        try
        {
            if (_connected)
                throw new InvalidOperationException("已连接，请勿重复连接；如需重连请先 CloseAsync。");

            // 重连前先等上一次接收循环完全退出（异常断开时循环已结束，此处立即返回），
            // 并释放旧 CTS——否则断线后直接重连会覆盖泄漏旧的 CancellationTokenSource。
            var previousLoop = _receiveLoopTask;
            if (previousLoop is Task loopTask)
            {
                try { await loopTask.ConfigureAwait(false); } catch { /* 旧循环内部已兜底 */ }
                _receiveLoopTask = null;
                try { _closeCts?.Dispose(); } catch { /* 关闭竞态忽略 */ }
                _closeCts = null;
            }

            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            // 连接超时（0=不限制）：触发起即 Dispose socket 强制中断握手。timeoutCts 提到 using 外声明，
            // 供握手完成后 NoDelay 阶段的超时竞态判定复用（IsCancellationRequested 在 Dispose 后仍可读）
            CancellationTokenSource? timeoutCts = null;
            using (timeoutCts = connectTimeoutMilliseconds > 0
                ? new CancellationTokenSource(connectTimeoutMilliseconds) : null)
            using (var linkedCts = timeoutCts == null
                ? null : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token))
            {
                CancellationToken effective = linkedCts == null ? cancellationToken : linkedCts.Token;
                using (effective.Register(() =>
                {
                    try { socket.Dispose(); } catch { /* 关闭竞态忽略 */ }
                }))
                {
                    try
                    {
                        await socket.ConnectAsync(host, port).ConfigureAwait(false);
                    }
                    // 超时/取消触发瞬间的中断表现为 ODE（socket 已 Dispose）或 SocketException（WSA 中断），
                    // 统一在此分流，保证超时恒以 TimeoutException、用户取消恒以 OperationCanceledException 收场
                    catch (Exception ex) when (effective.IsCancellationRequested
                        && (ex is ObjectDisposedException || ex is SocketException))
                    {
                        // 超时与用户取消分流：凭 TimeoutException 可区分"网络慢/不可达"与"主动取消"
                        if (timeoutCts != null && timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                            throw new TimeoutException($"连接 {host}:{port} 超时（{connectTimeoutMilliseconds}ms）。");
                        throw new OperationCanceledException("连接已取消。", cancellationToken);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                }
            }

            try
            {
                socket.NoDelay = true; // 设备通信默认关闭 Nagle，降低小包延迟
            }
            catch (ObjectDisposedException) when (timeoutCts != null && timeoutCts.IsCancellationRequested
                && !cancellationToken.IsCancellationRequested)
            {
                // 超时回调 Dispose socket 恰逢握手刚完成的极窄竞态：按超时口径收场（与上方超时文案一致）
                throw new TimeoutException($"连接 {host}:{port} 超时（{connectTimeoutMilliseconds}ms）。");
            }
            _socket = socket;
            _closeCts = new CancellationTokenSource();
            _closing = false;
            _connected = true;
            socketToRun = socket; // 按代捕获：Active 回调期间若被 CloseAsync 释放，循环仍以本次连接的 socket 实例安全退出
        }
        finally
        {
            _lifecycleLock.Release();
        }

        // 管线回调与接收循环启动移出生命周期锁：允许业务处理器在 OnChannelActiveAsync 内调 CloseAsync（此时
        // CloseAsync 走"循环未启动"分支释放 socket，新循环启动后首次 ReceiveAsync 即退出并统一触发 Inactive）
        await _pipeline.FireChannelActiveAsync().ConfigureAwait(false);
        _receiveLoopTask = Task.Run(() => ReceiveLoopAsync(socketToRun!));
    }

    /// <summary>
    /// 发送业务对象：从管线尾注入，经出站插件（编码器）变换为 byte[] 后写出。
    /// 多线程并发调用安全（内部串行化）；未连接时抛 <see cref="InvalidOperationException"/>。
    /// </summary>
    public async Task SendAsync(object message, CancellationToken cancellationToken = default)
    {
        if (message is null) throw new ArgumentNullException(nameof(message));
        if (!_connected)
            throw new InvalidOperationException("TCP 客户端尚未连接，无法发送。");

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _pipeline.SendOutboundAsync(message).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// 异步关闭连接（幂等）：等待接收循环退出并触发管线 ChannelInactive 后返回；
    /// 连接从未建立或已释放后调用为无操作。与 <see cref="ConnectAsync"/> 内部串行化，可安全并发调用。
    /// </summary>
    public async Task CloseAsync()
    {
        if (Volatile.Read(ref _disposed) == 1)
            return; // 已 Dispose（信号量等资源已释放）：幂等无操作，避免对已释放信号量 WaitAsync 抛 ObjectDisposedException

        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // 快照当代资源：await 期间即使有重连装入新一代连接，也只清理捕获的旧代，不误伤新连接
            var loop = _receiveLoopTask;
            var cts = _closeCts;

            _closing = true;
            if (loop is null)
            {
                // 接收循环尚未启动（如建连刚成功、Active 回调未返回）：直接释放 socket，
                // 循环启动后首次 ReceiveAsync 即退出，由 finally 统一翻转 IsConnected 并触发 Inactive。
                // 旧 CTS 一并释放（closeToken 已不在循环签名中，无在途引用），避免重连覆盖泄漏
                TryDisposeSocket();
                _connected = false;
                try { cts?.Dispose(); } catch { /* 关闭竞态忽略 */ }
                if (ReferenceEquals(_closeCts, cts))
                    _closeCts = null;
                return;
            }

            // 主动关闭必须先释放 socket 打断在途 ReceiveAsync：接收循环仅由"socket 异常/对端关闭"驱动退出，
            // 若先等循环退出再释放，连接存活时双方互等（CloseAsync 永久悬挂）。释放后循环以 ObjectDisposedException
            // 走正常退出路径，由 finally 统一翻转 IsConnected 并触发 Inactive，随后 await 立即返回。
            TryDisposeSocket();
            try { await loop.ConfigureAwait(false); } catch { /* 循环内部已兜底 */ }
            _receiveLoopTask = null;
            try { cts?.Dispose(); } catch { /* 关闭竞态忽略 */ }
            if (ReferenceEquals(_closeCts, cts))
                _closeCts = null;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    /// <summary>同步关闭（幂等）。**禁止在 UI 线程调用**——会阻塞 UI 线程等待接收循环退出，请 await <see cref="CloseAsync"/>。</summary>
    public void Dispose()
    {
        // 必须先执行关闭、后置位释放标志：CloseAsync 开头的 _disposed 守卫会把"已置位"当作已释放拦截。
        // 旧顺序（先置位再关闭）曾导致首次 Dispose 被守卫空转——socket 不释放、接收循环不停、ChannelInactive 不触发
        try
        {
            CloseAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // 关闭流程已知退出路径均已内部兜底；无论此处是否有异常逃逸，都必须继续置位并释放信号量资源
        }

        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return; // 幂等：二次/并发 Dispose 直接返回（信号量已释放，不可再进 CloseAsync）
        _sendLock.Dispose();
        _lifecycleLock.Dispose();
    }

    private async Task ReceiveLoopAsync(Socket socket)
    {
        var buffer = new byte[_receiveBufferSize];
        try
        {
            while (true)
            {
                int received = await socket
                    .ReceiveAsync(new ArraySegment<byte>(buffer), SocketFlags.None)
                    .ConfigureAwait(false);
                if (received == 0)
                    break; // 对端正常关闭（FIN）

                var chunk = new byte[received];
                Buffer.BlockCopy(buffer, 0, chunk, 0, received);
                await _pipeline.FireInboundAsync(chunk).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException || ex is ObjectDisposedException || ex is SocketException)
        {
            // 主动关闭（Cancel/Dispose）与对端断开（SocketException）为正常退出路径；
            // 但未发起主动关闭时收到的 SocketException（对端 RST/网络抖动）属异常断开，须告警以便运维区分掉线原因。
            if (ex is SocketException && !_closing)
                _pipeline.RaiseUnhandledException(ex);
        }
        catch (Exception ex)
        {
            _pipeline.RaiseUnhandledException(ex);
        }
        finally
        {
            _connected = false;
            TryDisposeSocket();
            await _pipeline.FireChannelInactiveAsync().ConfigureAwait(false);
        }
    }

    private async Task WriteToSocketAsync(object message, CancellationToken cancellationToken)
    {
        if (!(message is byte[] bytes))
            throw new InvalidOperationException(
                $"出站消息到达管线头时必须为 byte[]（实际为 {message.GetType().Name}），" +
                "请在出站方向补一个编码处理器（如 Utf8StringEncoder/LengthFieldEncoder/LineEncoder）。");
        if (!_connected)
            throw new InvalidOperationException("连接已关闭，无法写出。");

        var socket = _socket;
        if (socket is null)
            throw new InvalidOperationException("连接已关闭，无法写出。");

        try
        {
            // 发送已由客户端串行化；此处不复用调用方令牌（单次写出耗时极短，取消语义由 CloseAsync 承担）
            await socket.SendAsync(new ArraySegment<byte>(bytes), SocketFlags.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException)
        {
            // 写失败说明连接已坏：主动释放 socket 让接收循环感知断开（统一触发 ChannelInactive 并翻转 IsConnected），
            // 异常仍抛给 SendAsync 调用者；非主动关闭时同样触发 UnhandledException 告警（与接收循环口径一致）
            if (ex is SocketException && !_closing)
                _pipeline.RaiseUnhandledException(ex);
            TryDisposeSocket();
            throw;
        }
    }

    private void TryDisposeSocket()
    {
        var socket = Interlocked.Exchange(ref _socket, null);
        try { socket?.Dispose(); } catch { /* 关闭竞态忽略 */ }
    }
}
}
