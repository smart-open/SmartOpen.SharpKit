using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;

namespace KaiWu.Toolkit.EventBus
{
/// <summary>
/// 方案二：ConcurrentQueue + SemaphoreSlim。
/// 纯正的异步、无容量限制，读写无锁、性能极高；适合高吞吐、允许无背压的场景。
/// </summary>
public sealed class ConcurrentQueueEventQueue : IEventQueue
{
    private readonly ConcurrentQueue<object> _queue = new ConcurrentQueue<object>();
    private readonly SemaphoreSlim _signal = new SemaphoreSlim(initialCount: 0);
    private volatile bool _completed;
    private int _disposed;

    /// <inheritdoc />
    public bool TryEnqueue(object item)
    {
        if (_completed) // volatile 字段直接读（Volatile.Read 于 volatile 字段会触发 CS0420）
            return false;

        _queue.Enqueue(item);
        try
        {
            _signal.Release();
        }
        catch (ObjectDisposedException)
        {
            return false; // 与 Dispose 竞态（Release 前信号量被释放）→ 按关闭处理，契约：入队失败不抛异常
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask<object?> DequeueAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }

        return _queue.TryDequeue(out var item) ? item : null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return; // 二次 Dispose 会因 SemaphoreSlim 非 MOEE 抛 ObjectDisposedException，须防重入
        _completed = true;
        _signal.Dispose();
    }
}
}
