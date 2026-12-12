namespace KaiWu.Toolkit.EventBus
{
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Threading.Channels;
using KaiWu.Toolkit.Tracing;

/// <summary>
/// 后台队列事件总线：Publish 只做入队（立即返回），由单一后台消费线程顺序分发。
/// 订阅/异常隔离语义与 <see cref="EventBus"/> 一致（单订阅者失败不断链、集合快照遍历）；
/// 与 <see cref="EventBus"/> 相同，按**编译期事件类型 typeof(T)** 匹配订阅。
/// <para>
/// 队列实现可注入三选一（默认 <see cref="ChannelEventQueue"/>）：
/// <see cref="BlockingCollectionEventQueue"/> / <see cref="ConcurrentQueueEventQueue"/> / <see cref="ChannelEventQueue"/>。
/// </para>
/// <para>注意：发布时所在链路的 <see cref="TraceContext.TraceId"/> 会随事件传播，订阅者处理器内可取到同一 traceId。</para>
/// </summary>
public sealed class QueuedEventBus : IDisposable, IAsyncDisposable
{
    /// <summary>关闭哨兵：消费循环收到后退出。</summary>
    private sealed class ShutdownSignal
    {
        public static readonly ShutdownSignal Instance = new ShutdownSignal();
    }

    /// <summary>事件信封：携带编译期事件类型（与订阅键一致）与发布时的 traceId。</summary>
    private sealed class DispatchItem
    {
        public DispatchItem(Type eventType, object payload, string? traceId)
        {
            EventType = eventType;
            Payload = payload;
            TraceId = traceId;
        }

        public Type EventType { get; }
        public object Payload { get; }
        public string? TraceId { get; }
    }

    private sealed class Subscription
    {
        public Guid Id { get; set; } = Guid.Empty;
        public object Source { get; set; } = null!;
        public Func<object, Task> Handler { get; set; } = null!;
    }

    private sealed class SubscriptionToken : IDisposable
    {
        private Action? _unsubscribe;

        public SubscriptionToken(Action unsubscribe) => _unsubscribe = unsubscribe;

        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }

    private readonly object _gate = new object();
    private readonly Dictionary<Type, SubscriberList> _registry = new Dictionary<Type, SubscriberList>();

    /// <summary>
    /// 订阅列表 + 快照缓存：订阅/退订时（锁内）重建快照数组，Dispatch 时只读 volatile 引用——
    /// 稳态分发路径零分配、零拷贝、不进锁（原实现每个事件在锁内 ToArray）。
    /// </summary>
    private sealed class SubscriberList
    {
        public readonly List<Subscription> Items = new List<Subscription>();
        public volatile Subscription[] Snapshot = Array.Empty<Subscription>();
        public void RebuildSnapshot() => Snapshot = Items.ToArray();
    }
    private readonly IEventQueue _queue;
    private readonly CancellationTokenSource _cts = new CancellationTokenSource();
    private readonly Task _worker;
    private int _disposed;
    private long _inflight; // 在途异步订阅者计数（DisposeAsync 轮询等待其归零）

    /// <summary>缺省队列的有界容量。</summary>
    private const int DefaultBoundedCapacity = 100_000;

    /// <summary>创建后台队列事件总线（构造即启动后台消费线程）。</summary>
    /// <param name="queue">
    /// 后台队列实现；缺省为**容量 10 万的有界** <see cref="ChannelEventQueue"/>（订阅者长期阻塞时
    /// 防止事件无限堆积导致内存失控；满后 <see cref="Publish"/> 返回 false 由调用方决策）。
    /// 需要纯无界语义时显式传 <c>new ChannelEventQueue()</c>。
    /// </param>
    public QueuedEventBus(IEventQueue? queue = null)
    {
        _queue = queue ?? new ChannelEventQueue(DefaultBoundedCapacity);
        // 抑制 ExecutionContext 流动：构造若发生在某 TraceContext 作用域内，
        // 不得让 worker 线程残留 ambient traceId（否则无 traceId 的事件会被订阅者读到遗留 ID）
        using (ExecutionContext.SuppressFlow())
            _worker = Task.Run(RunAsync);
    }

    /// <summary>订阅者异常的通知通道。观察器自身的异常会被吞掉，以保证分发流程不受影响。</summary>
    public event Action<EventBusErrorEventArgs>? OnError;

    /// <summary>订阅同步处理器，返回可用于退订的句柄。</summary>
    public IDisposable Subscribe<T>(Action<T> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        return Add(typeof(T), handler, evt =>
        {
            handler((T)evt);
            return Task.CompletedTask;
        });
    }

    /// <summary>订阅异步处理器，返回可用于退订的句柄。</summary>
    public IDisposable SubscribeAsync<T>(Func<T, Task> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        return Add(typeof(T), handler, evt => handler((T)evt));
    }

    /// <summary>按处理器引用退订同步订阅。</summary>
    public void Unsubscribe<T>(Action<T> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        Remove(typeof(T), s => Equals(s.Source, handler));
    }

    /// <summary>按处理器引用退订异步订阅。</summary>
    public void UnsubscribeAsync<T>(Func<T, Task> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        Remove(typeof(T), s => Equals(s.Source, handler));
    }

    /// <summary>
    /// 发布事件：只做入队立即返回，由后台线程顺序分发（保证同队列事件的处理顺序）。
    /// 按**编译期类型 typeof(T)** 匹配订阅（与 <see cref="Subscribe{T}"/> 的注册键一致，
    /// 也与 <see cref="EventBus"/> 语义一致——订阅了基类型则以基类型发布即可送达）。
    /// 有界队列已满或总线已关闭时返回 false。
    /// <para>关闭竞态说明：哨兵之后、消费循环退出之前入队的事件可能不被分发（FIFO 已越过哨兵）。</para>
    /// </summary>
    public bool Publish<T>(T evt)
    {
        if (evt is null) throw new ArgumentNullException(nameof(evt));
        if (Volatile.Read(ref _disposed) != 0)
            return false; // 总线已关闭：不误导调用方（否则返回 true 但事件永不分发）
        return _queue.TryEnqueue(new DispatchItem(typeof(T), evt, TraceContext.TraceId));
    }

    #region 后台消费

    private async Task RunAsync()
    {
        while (true)
        {
            object? item;
            try
            {
                item = await _queue.DequeueAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException
                                       || ex is ChannelClosedException)
            {
                break; // 取消/通道关闭信号 → 消费循环正常退出（内置队列实现均把自身关闭信号转译为 null 返回，此处为防御性兜底）
            }
            catch (Exception ex)
            {
                // 其余异常 = 队列实现缺陷：消费循环即将死亡，必须经 OnError 留痕后再退出，不得静默消失
                // （出队阶段无关联事件类型，以总线自身类型作占位标明"总线内部故障"）
                ReportError(typeof(QueuedEventBus), ex);
                break;
            }

            if (item == null || item is ShutdownSignal)
                break;

            try
            {
                Dispatch(item);
            }
            catch (Exception ex)
            {
                // 兜底：Dispatch 内部已逐订阅者隔离，此处保证消费循环永不因分发故障死亡
                ReportError(item is DispatchItem envelope ? envelope.EventType : item.GetType(), ex);
            }
        }
    }

    private void Dispatch(object item)
    {
        var payload = item is DispatchItem envelope ? envelope : new DispatchItem(item.GetType(), item, null);
        var eventType = payload.EventType;

        // 恢复发布时的链路上下文（订阅者处理器内 TraceContext.TraceId 与发布方一致）
        using var traceScope = payload.TraceId is null ? null : TraceContext.Begin(payload.TraceId);

        foreach (var subscription in Snapshot(eventType))
        {
            try
            {
                var task = subscription.Handler(payload.Payload);
                if (task.Status != TaskStatus.RanToCompletion) // net48 无 IsCompletedSuccessfully
                {
                    TrackInflight(task);
                    ObserveFault(task, eventType);
                }
            }
            catch (Exception ex)
            {
                ReportError(eventType, ex);
            }
        }
    }

    /// <summary>跟踪在途异步订阅者，供 DisposeAsync 等待全部完成。</summary>
    private void TrackInflight(Task task)
    {
        Interlocked.Increment(ref _inflight);
        _ = task.ContinueWith(
            _ => Interlocked.Decrement(ref _inflight),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private Subscription[] Snapshot(Type eventType)
    {
        // TryGetValue 必须与 Add/Remove 的写互斥：Dictionary 非线程安全，并发写扩容时锁外读可能
        // 读到损坏的桶结构（死循环/错桶）。锁内只做一次查找返回 volatile 数组引用——零分配零拷贝。
        lock (_gate)
            return _registry.TryGetValue(eventType, out var list) ? list.Snapshot : Array.Empty<Subscription>();
    }

    private void ObserveFault(Task task, Type eventType)
    {
        // 无条件 continuation：Faulted 上报 OnError；Canceled 也须观察异常（否则 GC 终结时
        // 触发 UnobservedTaskException 噪音——OnlyOnFaulted 不会触碰 Canceled 任务）
        _ = task.ContinueWith(
            t =>
            {
                if (t.IsFaulted)
                    ReportError(eventType, t.Exception?.GetBaseException() ?? new InvalidOperationException("订阅者任务失败。"));
                else if (t.IsCanceled)
                    _ = t.Exception; // 静默观察，防止未观察异常
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void ReportError(Type eventType, Exception exception)
    {
        try
        {
            OnError?.Invoke(new EventBusErrorEventArgs(eventType, exception));
        }
        catch
        {
            // 错误观察器不得影响分发流程。
        }
    }

    private IDisposable Add(Type eventType, object source, Func<object, Task> handler)
    {
        var id = Guid.NewGuid();
        lock (_gate)
        {
            if (!_registry.TryGetValue(eventType, out var list))
            {
                list = new SubscriberList();
                _registry[eventType] = list;
            }

            list.Items.Add(new Subscription { Id = id, Source = source, Handler = handler });
            list.RebuildSnapshot();
        }

        return new SubscriptionToken(() => Remove(eventType, s => s.Id == id));
    }

    private void Remove(Type eventType, Func<Subscription, bool> predicate)
    {
        lock (_gate)
        {
            if (!_registry.TryGetValue(eventType, out var list))
                return;

            list.Items.RemoveAll(s => predicate(s));
            if (list.Items.Count == 0)
                _registry.Remove(eventType);
            else
                list.RebuildSnapshot();
        }
    }

    #endregion

    #region 关闭

    /// <summary>
    /// 同步关闭：等待队列中已有事件与在途异步订阅者完成后退出。幂等，重复调用安全。
    /// 注意：请勿在订阅者处理器内调用（会自死锁），后台线程卡死时本调用将一直阻塞。
    /// <para>警告：**不要在 UI 线程调用**——若订阅者处理器内部经 <c>Control.Invoke</c> 编组回 UI 线程，
    /// 两侧互等将永久死锁；UI 线程请使用 <see cref="DisposeAsync"/>（await），或改用
    /// <see cref="KaiWu.Toolkit.WinForms.ControlExtensions.BeginInvokeIfRequired"/> 类的异步编组。</para>
    /// </summary>
    public void Dispose()
        => DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// 异步关闭：入队关闭哨兵并等待后台线程处理完存量事件、在途异步订阅者全部完成后退出
    /// （队列 FIFO 保证哨兵最后被处理）。幂等，重复调用安全。
    /// <para>
    /// 兜底路径：有界队列已满导致哨兵入队失败时，改为取消消费循环——此时队列中存量事件会被丢弃
    /// （极端情况：发布方已把队列塞满，且无法再投递关闭哨兵）。
    /// </para>
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        // 哨兵入队失败（有界队列已满等极端情况）→ 取消消费循环作为兜底，避免关闭流程卡死
        if (!_queue.TryEnqueue(new ShutdownSignal()))
            _cts.Cancel();

        try
        {
            await _worker.ConfigureAwait(false);
        }
        catch
        {
            // 消费循环的所有已知退出路径都已内部处理，此处仅为兜底。
        }

        // 等待在途异步订阅者全部结束（其异常已随任务经 OnError 上报，不应发生在 Dispose 之后）。
        // 轮询计数而非等单次完成信号：排空过程中 worker 仍可能分发新事件使计数 0→1，
        // 单次 TCS 归零即置位会漏等最后一批。哨兵之后不会再有新入队，轮询必然收敛。
        while (Volatile.Read(ref _inflight) > 0)
            await Task.Delay(15, CancellationToken.None).ConfigureAwait(false);

        _queue.Dispose();
        _cts.Dispose();
    }

    #endregion
}
}
