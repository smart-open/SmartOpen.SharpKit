using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace KaiWu.Toolkit.EventBus
{
/// <summary>
/// 轻量级进程内发布/订阅总线。
/// 每个订阅者独立捕获异常，发布时对订阅集合取快照，避免遍历期间订阅/退订引发并发修改。
/// </summary>
public static class EventBus
{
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

    private static readonly object Gate = new object();
    private static readonly Dictionary<Type, SubscriberList> Registry = new Dictionary<Type, SubscriberList>();

    /// <summary>
    /// 订阅列表 + 快照缓存：订阅/退订时（锁内）重建快照数组，Publish 时只读 volatile 引用——
    /// 稳态发布路径零分配、零拷贝、不进锁（原实现每次 Publish 在锁内 ToArray）。
    /// </summary>
    private sealed class SubscriberList
    {
        public readonly List<Subscription> Items = new List<Subscription>();
        public volatile Subscription[] Snapshot = Array.Empty<Subscription>();
        public void RebuildSnapshot() => Snapshot = Items.ToArray();
    }

    /// <summary>
    /// 订阅者异常的通知通道。观察器自身的异常会被吞掉，以保证发布流程不受影响。
    /// </summary>
    public static event Action<EventBusErrorEventArgs>? OnError;

    /// <summary>订阅同步处理器，返回可用于退订的句柄。</summary>
    public static IDisposable Subscribe<T>(Action<T> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        return Add(typeof(T), handler, evt =>
        {
            handler((T)evt);
            return Task.CompletedTask;
        });
    }

    /// <summary>订阅异步处理器，返回可用于退订的句柄。</summary>
    public static IDisposable SubscribeAsync<T>(Func<T, Task> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        return Add(typeof(T), handler, evt => handler((T)evt));
    }

    /// <summary>按处理器引用退订同步订阅。</summary>
    public static void Unsubscribe<T>(Action<T> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        Remove(typeof(T), s => Equals(s.Source, handler));
    }

    /// <summary>按处理器引用退订异步订阅。</summary>
    public static void UnsubscribeAsync<T>(Func<T, Task> handler)
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        Remove(typeof(T), s => Equals(s.Source, handler));
    }

    /// <summary>
    /// 同步发布：同步订阅者顺序执行；异步订阅者以 fire-and-forget 方式执行，
    /// 其故障仍会经 <see cref="OnError"/> 上报。
    /// </summary>
    public static void Publish<T>(T evt)
    {
        if (evt is null) throw new ArgumentNullException(nameof(evt));

        foreach (var subscription in Snapshot(typeof(T)))
        {
            try
            {
                var task = subscription.Handler(evt);
                if (task.Status != TaskStatus.RanToCompletion) // net48 无 IsCompletedSuccessfully
                    ObserveFault(task, typeof(T));
            }
            catch (Exception ex)
            {
                ReportError(typeof(T), ex);
            }
        }
    }

    /// <summary>异步发布：依次等待全部订阅者（包含同步订阅者）。</summary>
    public static async Task PublishAsync<T>(T evt)
    {
        if (evt is null) throw new ArgumentNullException(nameof(evt));

        foreach (var subscription in Snapshot(typeof(T)))
        {
            try
            {
                await subscription.Handler(evt).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ReportError(typeof(T), ex);
            }
        }
    }

    /// <summary>清空所有事件类型的订阅。</summary>
    public static void Clear()
    {
        lock (Gate)
            Registry.Clear();
    }

    private static IDisposable Add(Type eventType, object source, Func<object, Task> handler)
    {
        var id = Guid.NewGuid();
        lock (Gate)
        {
            if (!Registry.TryGetValue(eventType, out var list))
            {
                list = new SubscriberList();
                Registry[eventType] = list;
            }

            list.Items.Add(new Subscription { Id = id, Source = source, Handler = handler });
            list.RebuildSnapshot();
        }

        return new SubscriptionToken(() => Remove(eventType, s => s.Id == id));
    }

    private static void Remove(Type eventType, Func<Subscription, bool> predicate)
    {
        lock (Gate)
        {
            if (!Registry.TryGetValue(eventType, out var list))
                return;

            list.Items.RemoveAll(s => predicate(s));
            if (list.Items.Count == 0)
                Registry.Remove(eventType);
            else
                list.RebuildSnapshot();
        }
    }

    private static Subscription[] Snapshot(Type eventType)
    {
        // TryGetValue 必须与 Add/Remove 的写互斥：Dictionary 非线程安全，并发写扩容时锁外读可能
        // 读到损坏的桶结构（死循环/错桶）。锁内只做一次查找返回 volatile 数组引用——零分配零拷贝。
        lock (Gate)
            return Registry.TryGetValue(eventType, out var list) ? list.Snapshot : Array.Empty<Subscription>();
    }

    private static void ObserveFault(Task task, Type eventType)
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

    private static void ReportError(Type eventType, Exception exception)
    {
        try
        {
            OnError?.Invoke(new EventBusErrorEventArgs(eventType, exception));
        }
        catch
        {
            // 错误观察器不得影响发布流程。
        }
    }
}
}
