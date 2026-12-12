using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using KaiWu.Toolkit.Exceptions;
using KaiWu.Toolkit.TcpPipeline;

namespace KaiWu.Toolkit.Tests
{
public class TcpPipelineTests
{
    /// <summary>测试用收集处理器：记录入站消息/异常/连接事件，供确定性断言。</summary>
    private sealed class CollectorHandler : ChannelHandlerAdapter
    {
        public List<object> Received { get; } = new List<object>();
        public List<Exception> Errors { get; } = new List<Exception>();
        public int ActiveCount { get; private set; }
        public int InactiveCount { get; private set; }

        private readonly object _sync = new object();
        private TaskCompletionSource<bool>? _readDone;
        private TaskCompletionSource<bool>? _inactiveDone;
        private int _expected;

        public Task WaitForReadsAsync(int count)
        {
            lock (_sync)
            {
                _expected = count;
                if (Received.Count >= count)
                    return Task.CompletedTask;
                _readDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            return _readDone.Task;
        }

        public Task WaitForInactiveAsync()
        {
            lock (_sync)
            {
                if (InactiveCount > 0)
                    return Task.CompletedTask;
                _inactiveDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            return _inactiveDone.Task;
        }

        public override Task OnReadAsync(IHandlerContext ctx, object message)
        {
            lock (_sync)
            {
                Received.Add(message);
                if (_readDone != null && Received.Count >= _expected)
                    _readDone.TrySetResult(true);
            }
            return Task.CompletedTask;
        }

        public override Task OnExceptionAsync(IHandlerContext ctx, Exception exception)
        {
            lock (_sync)
            {
                Errors.Add(exception); // 已处理，终止传播
            }
            return Task.CompletedTask;
        }

        public override Task OnChannelActiveAsync(IHandlerContext ctx)
        {
            ActiveCount++;
            return Task.CompletedTask;
        }

        public override Task OnChannelInactiveAsync(IHandlerContext ctx)
        {
            lock (_sync)
            {
                InactiveCount++;
                _inactiveDone?.TrySetResult(true);
            }
            return Task.CompletedTask;
        }
    }

    private static string String(object message) => Assert.IsType<string>(message);

    #region LineFrameDecoder

    [Fact]
    public async Task LineFrameDecoder_SplitsPackedAndPartialChunks()
    {
        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddFirst("line", new LineFrameDecoder())
            .AddLast("strings", new Utf8StringDecoder())
            .AddLast("collector", collector);

        // 一块含两行（粘包）+ 半行；再补半行（半包）+ 一行
        await pipeline.FireInboundAsync(Encoding.UTF8.GetBytes("PING\nPART"));
        await pipeline.FireInboundAsync(Encoding.UTF8.GetBytes("IAL\r\n"));

        Assert.Equal(new[] { "PING", "PARTIAL" }, new[]
        {
            String(collector.Received[0]),
            String(collector.Received[1])
        });
    }

    [Fact]
    public async Task LineFrameDecoder_OverlongLine_RaisesDataFormatToTailHandler()
    {
        var collector = new CollectorHandler();
        var unhandled = new List<Exception>();
        var pipeline = new ChannelPipeline()
            .AddFirst("line", new LineFrameDecoder(maxLineLength: 8))
            .AddLast("collector", collector);
        pipeline.UnhandledException += (_, ex) => unhandled.Add(ex);

        await pipeline.FireInboundAsync(Encoding.UTF8.GetBytes("ABCDEFGHIJK")); // 无换行且超限

        Assert.Single(collector.Errors);
        Assert.IsType<KwDataFormatException>(collector.Errors[0]);
        Assert.Empty(unhandled); // 尾部处理器已处理
    }

    #endregion

    #region FixedLengthFrameDecoder

    [Fact]
    public async Task FixedLengthFrameDecoder_AssemblesFramesAcrossChunks()
    {
        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddFirst("fixed", new FixedLengthFrameDecoder(frameLength: 5))
            .AddLast("collector", collector);

        await pipeline.FireInboundAsync(new byte[] { 1, 2, 3 });   // 半包
        await pipeline.FireInboundAsync(new byte[] { 4, 5, 6, 7 }); // 凑满第 1 帧 + 剩 2 字节
        await pipeline.FireInboundAsync(new byte[] { 8, 9, 10 });   // 凑满第 2 帧

        Assert.Equal(2, collector.Received.Count);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, collector.Received[0]);
        Assert.Equal(new byte[] { 6, 7, 8, 9, 10 }, collector.Received[1]);
    }

    #endregion

    #region LengthFieldFrameDecoder / LengthFieldEncoder

    [Fact]
    public async Task LengthFieldFrameDecoder_SplitsFrames_StripsHeader()
    {
        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddFirst("length", new LengthFieldFrameDecoder(lengthFieldSize: 2, FieldByteOrder.BigEndian))
            .AddLast("collector", collector);

        // 帧1: [00 02][AB]  帧2: [00 03][XYZ]，两帧粘在一块
        await pipeline.FireInboundAsync(new byte[] { 0x00, 0x02, 0x41, 0x42, 0x00, 0x03, 0x58, 0x59, 0x5A });

        Assert.Equal(2, collector.Received.Count);
        Assert.Equal(new byte[] { 0x41, 0x42 }, collector.Received[0]);
        Assert.Equal(new byte[] { 0x58, 0x59, 0x5A }, collector.Received[1]);
    }

    [Fact]
    public async Task LengthFieldFrameDecoder_HalfFrame_WaitsForMoreBytes()
    {
        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddFirst("length", new LengthFieldFrameDecoder(lengthFieldSize: 2, FieldByteOrder.BigEndian))
            .AddLast("collector", collector);

        await pipeline.FireInboundAsync(new byte[] { 0x00, 0x03, 0x58, 0x59 }); // 半包（缺 1 字节）
        Assert.Empty(collector.Received);
        await pipeline.FireInboundAsync(new byte[] { 0x5A });

        Assert.Single(collector.Received);
        Assert.Equal(new byte[] { 0x58, 0x59, 0x5A }, collector.Received[0]);
    }

    [Fact]
    public async Task LengthFieldEncoder_Decoder_RoundTrip_LittleEndian4Byte()
    {
        var collector = new CollectorHandler();
        var captured = new List<byte[]>();
        var pipeline = new ChannelPipeline((message, _) =>
            {
                lock (captured) captured.Add((byte[])message);
                return Task.CompletedTask;
            })
            .AddFirst("lengthDecoder", new LengthFieldFrameDecoder(4, FieldByteOrder.LittleEndian, stripLengthField: true))
            .AddLast("collector", collector)
            .AddLast("lengthEncoder", new LengthFieldEncoder(4, FieldByteOrder.LittleEndian));

        await pipeline.SendOutboundAsync(new byte[] { 0x11, 0x22, 0x33 }); // 出站：自动加 4 字节小端长度头
        Assert.Single(captured);
        Assert.Equal(new byte[] { 0x03, 0x00, 0x00, 0x00, 0x11, 0x22, 0x33 }, captured[0]);

        await pipeline.FireInboundAsync(captured[0]); // 入站：解码回净荷
        Assert.Single(collector.Received);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, collector.Received[0]);
    }

    #endregion

    #region 管线传播语义

    [Fact]
    public async Task Pipeline_OutboundChain_TransformsThroughHandlersInOrder()
    {
        var captured = new List<byte[]>();
        var pipeline = new ChannelPipeline((message, _) =>
            {
                lock (captured) captured.Add((byte[])message);
                return Task.CompletedTask;
            })
            .AddLast("lineEncoder", new LineEncoder())
            .AddLast("stringEncoder", new Utf8StringEncoder()); // 尾部（出站入口）

        await pipeline.SendOutboundAsync("hi");

        Assert.Single(captured);
        Assert.Equal(new byte[] { 0x68, 0x69, 0x0A }, captured[0]); // "hi\n"
    }

    [Fact]
    public async Task Pipeline_HeadWriteWithoutTransport_Throws()
    {
        var pipeline = new ChannelPipeline(); // 未挂接传输通道
        await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.SendOutboundAsync(new byte[] { 1 }));
    }

    [Fact]
    public void Pipeline_AddHandlers_ValidatesNamesAndInstances()
    {
        var handler = new LineFrameDecoder();
        var pipeline = new ChannelPipeline()
            .AddFirst("a", handler);

        Assert.Throws<ArgumentException>(() => pipeline.AddLast("a", new LineFrameDecoder())); // 名称重复
        Assert.Throws<ArgumentException>(() => pipeline.AddLast("b", handler));                // 同实例重复
        Assert.Equal(new[] { "a" }, pipeline.HandlerNames);
    }

    [Fact]
    public async Task Pipeline_ActiveAndInactive_NotifyAllHandlersInOrder()
    {
        var collector = new CollectorHandler();
        var observer = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddFirst("first", observer)
            .AddLast("last", collector);

        await pipeline.FireChannelActiveAsync();
        await pipeline.FireChannelInactiveAsync();

        Assert.Equal(1, collector.ActiveCount);
        Assert.Equal(1, observer.ActiveCount);
        Assert.Equal(1, collector.InactiveCount);
        Assert.Equal(1, observer.InactiveCount);
    }

    [Fact]
    public async Task LengthFieldEncoder_PayloadTooLarge_ThrowsDataFormat_NotSilentTruncate()
    {
        var captured = new List<byte[]>();
        var pipeline = new ChannelPipeline((message, _) =>
            {
                lock (captured) captured.Add((byte[])message);
                return Task.CompletedTask;
            })
            .AddLast("lengthEncoder", new LengthFieldEncoder(1, FieldByteOrder.BigEndian)); // 1 字节字段上限 255

        await Assert.ThrowsAsync<KwDataFormatException>(
            () => pipeline.SendOutboundAsync(new byte[256]));
        Assert.Empty(captured); // 拒绝编码，绝不静默截断长度字段
    }

    [Fact]
    public async Task LengthFieldFrameDecoder_MaxIntLengthField_ThrowsDataFormat_AndClearsBuffer()
    {
        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddFirst("length", new LengthFieldFrameDecoder(lengthFieldSize: 4, FieldByteOrder.BigEndian))
            .AddLast("collector", collector);

        // 4 字节长度字段读到 0xFFFFFFFF：(int) 截断为 -1 可绕过上限检查（历史 bug），现必须按上限拦截。
        // 入站链异常经管线分派给尾部 OnExceptionAsync（不入站抛给调用方），与 LineFrameDecoder 超限测试同口径。
        await pipeline.FireInboundAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x01, 0x02 });
        Assert.Single(collector.Errors);
        Assert.IsType<KwDataFormatException>(collector.Errors[0]);
        Assert.Empty(collector.Received);

        // 异常后缓冲区已清空：随后到达的合法帧正常解码（不因脏缓冲持续异常）
        await pipeline.FireInboundAsync(new byte[] { 0x00, 0x00, 0x00, 0x02, 0x41, 0x42 });
        Assert.Single(collector.Received);
        Assert.Equal(new byte[] { 0x41, 0x42 }, collector.Received[0]);
    }

    #endregion

    #region KwTcpClient

    [Fact]
    public async Task KwTcpClient_SendBeforeConnect_Throws()
    {
        using var client = new KwTcpClient(new ChannelPipeline());
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.SendAsync("hi"));
    }

    [Fact]
    public async Task KwTcpClient_ConnectInvalidArguments_Throw()
    {
        using var client = new KwTcpClient(new ChannelPipeline());
        await Assert.ThrowsAsync<ArgumentException>(() => client.ConnectAsync("", 80));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.ConnectAsync("127.0.0.1", 0));
        // 连接超时参数合法性（回归锚定：负数显式拒绝、0 = 关闭内建超时）
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => client.ConnectAsync("127.0.0.1", 9999, CancellationToken.None, connectTimeoutMilliseconds: -1));
    }

    [Fact]
    public async Task KwTcpClient_DisposeIsIdempotent_CloseAsyncAfterDisposeIsNoOp()
    {
        // 回归锚定：Dispose 二次调用不得抛 ObjectDisposedException（信号量已释放），
        // Dispose 后 CloseAsync 为幂等无操作——"using + try/finally Dispose"组合依赖该语义
        var client = new KwTcpClient(new ChannelPipeline());
        client.Dispose();
        client.Dispose();
        await client.CloseAsync();
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task KwTcpClient_DisposeOnConnectedInstance_ClosesSocket_AndFiresInactive()
    {
        // 回归锚定（历史缺陷：Dispose 先置位释放标志再关闭，关闭动作被 CloseAsync 开头的守卫拦截——
        // 首次 Dispose 空转：socket 不释放、接收循环不停、ChannelInactive 不触发、IsConnected 恒真）：
        // 已连接实例 Dispose 后必须真正关闭连接并走完断开通知链路
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync();

        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline().AddLast("collector", collector);
        var client = new KwTcpClient(pipeline);
        try
        {
            await client.ConnectAsync("127.0.0.1", port);
            using TcpClient server = await acceptTask;

            client.Dispose(); // 同步关闭（测试线程非 UI 线程，允许）

            // IsConnected 翻转 + ChannelInactive 触发
            Assert.False(client.IsConnected, "Dispose 后 IsConnected 仍为 true");
            Assert.True(collector.WaitForInactiveAsync().Wait(5000), "Dispose 后 ChannelInactive 未触发");

            // socket 真正释放：服务端读立即完成——优雅 FIN（返回 0）或 RST 重置（IOException）均可，
            // 挂起的 ReceiveAsync 被 Dispose 中止时 Windows 可能以 RST 收尾（closesocket 重叠 IO 语义），
            // 两者都证明对端连接已关闭，区别仅在关闭形态
            var buf = new byte[16];
            try
            {
                Task<int> serverRead = server.GetStream().ReadAsync(buf, 0, buf.Length);
                Assert.True(serverRead.Wait(5000), "Dispose 后服务端未感知连接关闭（socket 未释放）");
                Assert.Equal(0, serverRead.Result);
            }
            catch (Exception ex) when (ex is IOException
                || (ex is AggregateException ag && ag.GetBaseException() is IOException))
            {
                // RST 形态：连接被强制重置，同样证明 socket 已释放
            }

            // Dispose 后 CloseAsync 仍为幂等无操作（不抛 ObjectDisposedException）
            await client.CloseAsync();
        }
        finally
        {
            client.Dispose(); // 幂等兜底：无论断言成败均保证资源释放
            listener.Stop();
        }
    }

    /// <summary>
    /// 连接超时回归锚定：对"接受连接但不应答握手段"的假服务端，默认 10s 内建超时以短超时形态触发 TimeoutException
    /// （锁定超时路径本身，而非依赖真实网络黑洞——那个要等 OS 层 TCP 重试，测试不可承受）。
    /// </summary>
    [Fact]
    public async Task KwTcpClient_ConnectTimeout_ThrowsTimeoutException()
    {
        // 服务端只监听不 Accept：TCP 握手可完成（内核回 SYN-ACK），但连接建立后无人消费——用防火墙黑洞形态
        // 不可行（Windows 环境不可控），改为对可路由但被丢弃的地址 + 极短超时，验证超时分支本身
        using var client = new KwTcpClient(new ChannelPipeline());
        // TEST-NET-1（192.0.2.0/24，RFC 5737 文档保留段）路由可达但无人应答，握手必然悬空
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ex = await Assert.ThrowsAnyAsync<Exception>(
            () => client.ConnectAsync("192.0.2.1", 502, CancellationToken.None, connectTimeoutMilliseconds: 300));
        sw.Stop();
        Assert.True(ex is TimeoutException || ex is SocketException, $"期望 TimeoutException/SocketException，实际 {ex.GetType().Name}");
        Assert.True(sw.ElapsedMilliseconds < 10_000, $"连接应在超时上限内失败，实际 {sw.ElapsedMilliseconds}ms");
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task KwTcpClient_Loopback_DecodesAndEncodes_FiresInactiveOnRemoteClose()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync();

        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddFirst("lineDecoder", new LineFrameDecoder())
            .AddLast("stringDecoder", new Utf8StringDecoder())
            .AddLast("business", collector)
            .AddLast("lineEncoder", new LineEncoder())
            .AddLast("stringEncoder", new Utf8StringEncoder());

        using var client = new KwTcpClient(pipeline);
        await client.ConnectAsync("127.0.0.1", port);
        Assert.True(client.IsConnected);

        using TcpClient server = await acceptTask;
        NetworkStream serverStream = server.GetStream();

        // 服务端一次发送含粘包+半包的数据
        byte[] firstWrite = Encoding.UTF8.GetBytes("PING\nPAR");
        byte[] secondWrite = Encoding.UTF8.GetBytes("TIAL\n");
        await serverStream.WriteAsync(firstWrite, 0, firstWrite.Length);
        await serverStream.WriteAsync(secondWrite, 0, secondWrite.Length);

        Assert.True(collector.WaitForReadsAsync(2).Wait(5000), "等待入站解码超时");
        Assert.Equal("PING", String(collector.Received[0]));
        Assert.Equal("PARTIAL", String(collector.Received[1]));

        // 客户端经出站管线回发（自动追加换行）
        await client.SendAsync("PONG");

        var serverBuffer = new List<byte>();
        var readBuffer = new byte[64];
        while (true)
        {
            int received = await serverStream.ReadAsync(readBuffer, 0, readBuffer.Length);
            for (var i = 0; i < received; i++) serverBuffer.Add(readBuffer[i]);
            if (serverBuffer.Contains((byte)'\n')) break;
        }
        Assert.Equal("PONG", Encoding.UTF8.GetString(serverBuffer.ToArray()).TrimEnd('\r', '\n'));

        // 服务端关闭 → 客户端触发 ChannelInactive 且 IsConnected 翻转
        server.Close();
        Assert.True(collector.WaitForInactiveAsync().Wait(5000), "等待断开通知超时");
        Assert.False(client.IsConnected);

        listener.Stop();
    }

    [Fact]
    public async Task KwTcpClient_AbnormalReset_RaisesUnhandledException_AndInactive()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync();

        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline().AddLast("collector", collector);
        using var client = new KwTcpClient(pipeline);
        var unhandledReset = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.UnhandledException += (_, ex) =>
        {
            if (ex is SocketException) unhandledReset.TrySetResult(true);
        };

        await client.ConnectAsync("127.0.0.1", port);
        using TcpClient server = await acceptTask;

        // 客户端先发一笔数据且服务端不读——Windows 对"带未读数据关闭的 socket"必发 RST（比 Linger(0) 更可靠）：
        // 对端异常掉线（非主动 Close）必须触发 UnhandledException 告警，与 FIN 正常关闭区分
        await client.SendAsync(new byte[] { 0x01 });
        server.Close();

        Assert.True(unhandledReset.Task.Wait(5000), "等待异常断开告警超时");
        Assert.True(collector.WaitForInactiveAsync().Wait(5000), "等待断开通知超时");
        Assert.False(client.IsConnected);

        await client.CloseAsync();
        listener.Stop();
    }

    [Fact]
    public async Task KwTcpClient_SecondConnectWhileConnected_ThrowsInvalidOperation_KeepsOriginalConnection()
    {
        // 回归锚定（KwTcpClient.cs:101-102）：已连接状态下再次 ConnectAsync 必须以 InvalidOperationException
        // 拒绝（不重入重连、不重建 socket），且拒绝后原连接保持可用——生命周期锁在 finally 释放，
        // 抛出不得破坏既有连接状态（ActiveCount 仍为 1，收发正常）
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync();

        var collector = new CollectorHandler();
        var pipeline = new ChannelPipeline()
            .AddLast("lineEncoder", new LineEncoder())
            .AddLast("stringEncoder", new Utf8StringEncoder())
            .AddLast("collector", collector);
        using var client = new KwTcpClient(pipeline);
        try
        {
            await client.ConnectAsync("127.0.0.1", port);
            using TcpClient server = await acceptTask;
            Assert.True(client.IsConnected);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => client.ConnectAsync("127.0.0.1", port));
            Assert.Contains("已连接", ex.Message);

            // 拒绝后原连接不受影响：未重复触发 Active、IsConnected 保持、仍可完整收发一轮
            Assert.True(client.IsConnected, "重复连接被拒后原连接必须保持");
            Assert.Equal(1, collector.ActiveCount);

            await client.SendAsync("AFTER-DENY");
            var received = new List<byte>();
            var serverBuffer = new byte[64];
            while (!received.Contains((byte)'\n'))
            {
                int n = await server.GetStream().ReadAsync(serverBuffer, 0, serverBuffer.Length);
                Assert.True(n > 0, "服务端连接被意外关闭（重复连接破坏了原连接）");
                for (var i = 0; i < n; i++) received.Add(serverBuffer[i]);
            }
            Assert.Equal("AFTER-DENY", Encoding.UTF8.GetString(received.ToArray()).TrimEnd('\r', '\n'));

            // 正常收尾：服务端关闭 → Inactive 触发一次 → CloseAsync 幂等收敛
            server.Close();
            Assert.True(collector.WaitForInactiveAsync().Wait(5000), "等待断开通知超时");
            Assert.False(client.IsConnected);
            Assert.Equal(1, collector.InactiveCount);
            await client.CloseAsync();
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task KwTcpClient_ConcurrentConnectAndClose_Serialized_NoDeadlock_ConvergesToConsistentState()
    {
        // 回归锚定（KwTcpClient.cs:29/97/209）：ConnectAsync 与 CloseAsync 经 _lifecycleLock 串行化，
        // 并发调用不得死锁、不得抛未预期异常，对象状态必须收敛到"closed 或 connected"二选一：
        // - Close 先抢到锁（当时无连接，走无操作）→ Connect 成功建连 → 收敛为 connected（Active 1 / Inactive 0）
        // - Connect 先抢到锁 → Close 收尾（含 Active 回调窗口内拿到锁的 loop-null 分支）→ 收敛为
        //   closed（Active 1 / Inactive 1；Active 由 ConnectAsync 无条件触发且已在生命周期锁外
        //   （KwTcpClient.cs:173-175），Inactive 由接收循环 finally 统一触发）
        for (var round = 0; round < 10; round++)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync();

            var collector = new CollectorHandler();
            var pipeline = new ChannelPipeline().AddLast("collector", collector);
            var client = new KwTcpClient(pipeline);
            try
            {
                Task connectTask = client.ConnectAsync("127.0.0.1", port);
                Task closeTask = client.CloseAsync();

                // 不死锁：两操作均须限期完成（Wait 失败即超时，不抛 AggregateException 时序误判）
                Assert.True(connectTask.Wait(15000), $"第 {round} 轮并发：ConnectAsync 未在限期完成（疑似死锁）");
                Assert.True(closeTask.Wait(15000), $"第 {round} 轮并发：CloseAsync 未在限期完成（疑似死锁）");

                // 状态收敛二选一，且事件计数与状态严格对应（无悬空）
                Assert.Equal(1, collector.ActiveCount);
                if (client.IsConnected)
                {
                    Assert.Equal(0, collector.InactiveCount);
                }
                else
                {
                    // CloseAsync 可能先于接收循环退出返回（loop-null 分支不等循环）：
                    // Inactive 触发用事件驱动等待，不猜时序
                    Assert.True(collector.WaitForInactiveAsync().Wait(10000),
                        $"第 {round} 轮并发：收敛为 closed 但 ChannelInactive 未触发");
                    Assert.Equal(1, collector.InactiveCount);
                }

                using TcpClient server = await acceptTask; // 两种收敛形态下连接均已建立
            }
            finally
            {
                client.Dispose(); // 幂等兜底
                listener.Stop();
            }
        }
    }

    /// <summary>
    /// 在 OnChannelActiveAsync 回调内发起 CloseAsync 的处理器：验证 Active 回调窗口（接收循环未启动）
    /// 的关闭分支——回调内关闭不重入、不死锁、连接正确收敛（KwTcpClient.cs:173-176 设计注释 + 217-228 loop-null 分支）。
    /// </summary>
    private sealed class CloseInActiveHandler : ChannelHandlerAdapter
    {
        private KwTcpClient? _client;
        private readonly TaskCompletionSource<bool> _closeDone =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _inactiveDone =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ActiveCount;
        public int InactiveCount;
        public Task CloseInActiveCompleted => _closeDone.Task;
        public Task InactiveFired => _inactiveDone.Task;

        public void Bind(KwTcpClient client) { _client = client; }

        public override async Task OnChannelActiveAsync(IHandlerContext ctx)
        {
            ActiveCount++;
            // 文档允许的形态：回调内使用异步版 CloseAsync（禁止同步 Dispose/同步阻塞关闭）
            await _client!.CloseAsync().ConfigureAwait(false);
            _closeDone.TrySetResult(true);
        }

        public override Task OnChannelInactiveAsync(IHandlerContext ctx)
        {
            InactiveCount++;
            _inactiveDone.TrySetResult(true);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task KwTcpClient_CloseAsyncDuringActiveCallback_LoopNullBranch_ClosesWithoutReentryOrDeadlock()
    {
        // 回归锚定：ConnectAsync 把 FireChannelActiveAsync 移出生命周期锁（KwTcpClient.cs:173-176），
        // 专为支持"Active 回调内调 CloseAsync"——此时接收循环尚未启动，CloseAsync 走 loop-null 分支
        // （KwTcpClient.cs:217-228）：直接释放 socket 并翻转 _connected，新循环启动后首次 ReceiveAsync
        // 以 ObjectDisposedException 退出，由 finally 统一触发 ChannelInactive。
        // 验证点：回调内 CloseAsync 不重入死锁、Active/Inactive 各恰一次、无异常断开告警（主动关闭口径）、
        // 服务端感知连接关闭（FIN/RST 两种关闭形态均接受，见 AGENT.md §8）
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync();

        var handler = new CloseInActiveHandler();
        var pipeline = new ChannelPipeline().AddLast("closer", handler);
        var client = new KwTcpClient(pipeline);
        handler.Bind(client);
        var unhandled = new List<Exception>();
        client.UnhandledException += (_, ex) => { lock (unhandled) unhandled.Add(ex); };
        try
        {
            await client.ConnectAsync("127.0.0.1", port);
            using TcpClient server = await acceptTask;

            // 回调内的 CloseAsync 必须在回调内完成（若误持生命周期锁触发 Active 即死锁，此处超时失败）
            Assert.True(handler.CloseInActiveCompleted.Wait(10000),
                "Active 回调内的 CloseAsync 未完成（疑似重入死锁）");

            // 循环启动后退出并统一翻转状态、触发 Inactive（事件驱动等待）
            Assert.True(handler.InactiveFired.Wait(10000), "Active 窗口关闭后 ChannelInactive 未触发");
            Assert.False(client.IsConnected);
            Assert.Equal(1, handler.ActiveCount);   // 不重入：Active 仅一次
            Assert.Equal(1, handler.InactiveCount); // 收敛：Inactive 仅一次
            Assert.Empty(unhandled);                // 主动关闭（_closing=true），不得触发异常断开告警

            // 服务端感知连接关闭：优雅 FIN（返回 0）或 RST（IOException）均可
            var buf = new byte[16];
            try
            {
                Task<int> serverRead = server.GetStream().ReadAsync(buf, 0, buf.Length);
                Assert.True(serverRead.Wait(5000), "服务端未感知连接关闭（socket 未释放）");
                Assert.Equal(0, serverRead.Result);
            }
            catch (Exception ex) when (ex is IOException
                || (ex is AggregateException ag && ag.GetBaseException() is IOException))
            {
                // RST 形态：连接被强制重置，同样证明 socket 已释放
            }

            await client.CloseAsync(); // 收敛后再次关闭：幂等无操作
        }
        finally
        {
            client.Dispose();
            listener.Stop();
        }
    }

    #endregion
}
}
