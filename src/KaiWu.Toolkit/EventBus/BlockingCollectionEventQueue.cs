using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace KaiWu.Toolkit.EventBus
{
/// <summary>
/// 方案一：BlockingCollection + 常驻泵线程。
/// 自带容量限制（满了 TryEnqueue 返回 false 形成背压）；内部一条常驻后台线程阻塞 Take 并把事件
/// 转入**容量 1 的有界**内部 Channel，<see cref="DequeueAsync"/> 只读 Channel——阻塞等待发生在专用线程上
/// （避免线程池饥饿时 Take 得不到调度造成分发停顿），逐条事件不反复创建/销毁线程；
/// 内部通道仅作搬运缓冲（容量 1），BlockingCollection 的容量 N 就是唯一真实背压上限。
/// 适合 .NET Framework 4.x 风格的传统场景与迁移代码。
/// </summary>
public sealed class BlockingCollectionEventQueue : IEventQueue
{
    private readonly BlockingCollection<object> _collection;
    private readonly Channel<object> _pump;
    private readonly CancellationTokenSource _pumpCts = new CancellationTokenSource();

    /// <summary>创建队列并启动常驻泵线程。</summary>
    /// <param name="boundedCapacity">队列容量上限（默认 10000），超出时入队失败。</param>
    public BlockingCollectionEventQueue(int boundedCapacity = 10_000)
    {
        if (boundedCapacity < 1)
            throw new ArgumentOutOfRangeException(nameof(boundedCapacity), "容量必须大于 0。");

        _collection = new BlockingCollection<object>(boundedCapacity);
        // 内部通道仅作搬运缓冲（容量 1）：真实背压上限就是 BC 的 boundedCapacity，
        // 避免"BC 满载 + 通道又囤 N 条"导致实际在途容量翻倍、背压点推迟
        _pump = Channel.CreateBounded<object>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });
        new Thread(() => PumpLoopAsync().GetAwaiter().GetResult())
        {
            IsBackground = true,
            Name = "KaiWu.Toolkit.BlockingCollectionEventQueue.Pump"
        }.Start();
    }

    /// <inheritdoc />
    /// <remarks>队列已关闭（Dispose/CompleteAdding）或已满时返回 false，不抛异常。</remarks>
    public bool TryEnqueue(object item)
    {
        try
        {
            return _collection.TryAdd(item);
        }
        catch (Exception ex) when (ex is ObjectDisposedException || ex is InvalidOperationException)
        {
            return false; // 与其他队列实现的关闭竞态契约一致
        }
    }

    /// <inheritdoc />
    /// <remarks>阻塞等待由常驻泵线程承担，本方法只读内部 Channel，不占线程池阻塞线程。</remarks>
    public async ValueTask<object?> DequeueAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _pump.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException
                                   || ex is ObjectDisposedException
                                   || ex is InvalidOperationException)
        {
            return null; // 取消/队列关闭 → 消费循环退出
        }
    }

    /// <summary>泵线程主循环：阻塞消费 BlockingCollection，转发到有界内部 Channel（写满即阻塞，传导背压）。</summary>
    private async Task PumpLoopAsync()
    {
        try
        {
            foreach (var item in _collection.GetConsumingEnumerable(_pumpCts.Token))
                await _pump.Writer.WriteAsync(item, _pumpCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException
                                   || ex is ObjectDisposedException
                                   || ex is InvalidOperationException)
        {
            // 取消/集合关闭 → 泵线程退出
        }
        finally
        {
            _pump.Writer.TryComplete(); // 通知消费侧：队列已终结
        }
    }

    /// <summary>
    /// 关闭队列（幂等）。注意：立即取消泵线程，**BlockingCollection 中的存量事件会被丢弃**；
    /// 需要优雅排空时，请消费至 <see cref="DequeueAsync"/> 返回 null 后再 Dispose。
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return; // 二次 Dispose 会因 CompleteAdding/Dispose 非 MOEE 抛 ObjectDisposedException，须防重入
        _pumpCts.Cancel();  // 先取消：泵线程立即退出，不等待 Take 阻塞自然解除
        _collection.CompleteAdding();
        _collection.Dispose();
    }

    private int _disposed;
}
}
