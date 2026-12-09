using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;

namespace KaiWu.Toolkit.Concurrency
{
/// <summary>
/// 异步工作队列：真正的生产者-消费者。入队立即返回，由单后台线程按序消费处理；
/// 处理异常通过 onError 回调上报，不中断队列。
/// 关闭语义：DisposeAsync 先完成入队，消费线程把存量工作项全部处理完再退出（幂等）。
/// 注意：请勿在处理器内调用 Dispose（会自死锁）；处理器卡死时关闭将一直阻塞。
/// <para>TraceContext 语义：构造时抑制 ExecutionContext 流动（防止 ambient traceId 固化到消费线程），
/// 工作项处理器内 <see cref="KaiWu.Toolkit.Tracing.TraceContext.TraceId"/> 恒为 null——
/// 需要链路追踪请在工作项内自行携带 ID 并在 handler 中 <c>TraceContext.Begin(id)</c>
/// （与 <see cref="KaiWu.Toolkit.EventBus.QueuedEventBus"/> 的"按事件恢复 traceId"语义不同，后者可随事件传播）。</para>
/// </summary>
/// <typeparam name="T">工作项类型。</typeparam>
public sealed class AsyncWorkerQueue<T> : IDisposable, IAsyncDisposable
{
    private readonly Channel<T> _channel;
    private readonly Func<T, Task> _handler;
    private readonly Action<Exception>? _onError;
    private readonly Task _consumer;
    private int _disposed;

    /// <param name="handler">工作项处理器（后台线程按序调用）。</param>
    /// <param name="onError">单条处理异常回调（不中断队列）。</param>
    /// <param name="boundedCapacity">有界容量（默认无界）；满了 TryEnqueue 返回 false 形成背压。</param>
    public AsyncWorkerQueue(Func<T, Task> handler, Action<Exception>? onError = null, int? boundedCapacity = null)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        if (boundedCapacity != null && boundedCapacity < 1)
            throw new ArgumentOutOfRangeException(nameof(boundedCapacity), "有界容量必须大于 0。");

        _handler = handler;
        _onError = onError;
        _channel = boundedCapacity is int capacity
            ? Channel.CreateBounded<T>(capacity)
            : Channel.CreateUnbounded<T>(new UnboundedChannelOptions { SingleReader = true }); // 单读者省去并发读检查
        // SuppressFlow：防止构造点恰在 TraceContext.Begin 作用域内时，把那条 ambient traceId
        // 永久固化到消费线程（此后所有工作项的 tid 都串到一条假链路上）
        using (ExecutionContext.SuppressFlow())
            _consumer = Task.Run(ConsumeAsync);
    }

    /// <summary>入队（立即返回）；有界队列已满或已关闭时返回 false。</summary>
    public bool TryEnqueue(T item) => _channel.Writer.TryWrite(item);

    /// <summary>异步入队（有界队列满时等待空位）。队列已关闭时抛 <see cref="ChannelClosedException"/>——需要"满即放弃"语义请用 <see cref="TryEnqueue"/>。</summary>
    public async Task EnqueueAsync(T item, CancellationToken cancellationToken = default)
        => await _channel.Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);

    /// <summary>完成入队并等待存量工作项全部处理完（异步优雅关闭，幂等）。</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _channel.Writer.TryComplete();
        try
        {
            await _consumer.ConfigureAwait(false);
        }
        catch
        {
            // 消费循环退出路径已内部处理，兜底。
        }
    }

    /// <summary>
    /// 同步关闭（幂等）：阻塞等待存量工作项处理完成。请勿在处理器内调用（会自死锁）。
    /// <para>警告：**不要在 UI 线程调用**——若工作项处理器内部经 <c>Control.Invoke</c> 编组回 UI 线程，
    /// 两侧互等将永久死锁；UI 线程请 await <see cref="DisposeAsync"/>。</para>
    /// </summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private async Task ConsumeAsync()
    {
        // 不带取消令牌：TryComplete 后循环把存量排空再自然结束，保证关闭时不丢工作项。
        // net48 的 ChannelReader 无 ReadAllAsync（netstandard2.1 独有），改 WaitToReadAsync + TryRead
        while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (_channel.Reader.TryRead(out var item))
            {
                try
                {
                    await _handler(item).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    ReportError(ex);
                }
            }
        }
    }

    private void ReportError(Exception ex)
    {
        try
        {
            _onError?.Invoke(ex);
        }
        catch
        {
            // 错误回调自身异常不得影响消费循环。
        }
    }
}
}
