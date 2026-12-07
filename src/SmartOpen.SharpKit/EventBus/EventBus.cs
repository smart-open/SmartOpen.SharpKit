namespace SmartOpen.SharpKit.EventBus;

/// <summary>
/// 轻量级进程内发布/订阅总线。
/// 每个订阅者独立捕获异常，发布时对订阅集合取快照，避免遍历期间订阅/退订引发并发修改。
/// </summary>
public static class EventBus
{
    private sealed class Subscription
    {
        public required Guid Id { get; init; }
        public required object Source { get; init; }
        public required Func<object, Task> Handler { get; init; }
    }

    private sealed class SubscriptionToken : IDisposable
    {
        private Action? _unsubscribe;

        public SubscriptionToken(Action unsubscribe) => _unsubscribe = unsubscribe;

        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<Type, List<Subscription>> Registry = new();

    /// <summary>
    /// 订阅者异常的通知通道。观察器自身的异常会被吞掉，以保证发布流程不受影响。
    /// </summary>
    public static event Action<EventBusErrorEventArgs>? OnError;

    /// <summary>订阅同步处理器，返回可用于退订的句柄。</summary>
    public static IDisposable Subscribe<T>(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Add(typeof(T), handler, evt =>
        {
            handler((T)evt);
            return Task.CompletedTask;
        });
    }

    /// <summary>订阅异步处理器，返回可用于退订的句柄。</summary>
    public static IDisposable SubscribeAsync<T>(Func<T, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Add(typeof(T), handler, evt => handler((T)evt));
    }

    /// <summary>按处理器引用退订同步订阅。</summary>
    public static void Unsubscribe<T>(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Remove(typeof(T), s => Equals(s.Source, handler));
    }

    /// <summary>按处理器引用退订异步订阅。</summary>
    public static void UnsubscribeAsync<T>(Func<T, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Remove(typeof(T), s => Equals(s.Source, handler));
    }

    /// <summary>
    /// 同步发布：同步订阅者顺序执行；异步订阅者以 fire-and-forget 方式执行，
    /// 其故障仍会经 <see cref="OnError"/> 上报。
    /// </summary>
    public static void Publish<T>(T evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        foreach (var subscription in Snapshot(typeof(T)))
        {
            try
            {
                var task = subscription.Handler(evt);
                if (!task.IsCompletedSuccessfully)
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
        ArgumentNullException.ThrowIfNull(evt);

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
                list = new List<Subscription>();
                Registry[eventType] = list;
            }

            list.Add(new Subscription { Id = id, Source = source, Handler = handler });
        }

        return new SubscriptionToken(() => Remove(eventType, s => s.Id == id));
    }

    private static void Remove(Type eventType, Func<Subscription, bool> predicate)
    {
        lock (Gate)
        {
            if (!Registry.TryGetValue(eventType, out var list))
                return;

            list.RemoveAll(s => predicate(s));
            if (list.Count == 0)
                Registry.Remove(eventType);
        }
    }

    private static Subscription[] Snapshot(Type eventType)
    {
        lock (Gate)
            return Registry.TryGetValue(eventType, out var list) ? list.ToArray() : Array.Empty<Subscription>();
    }

    private static void ObserveFault(Task task, Type eventType)
    {
        _ = task.ContinueWith(
            t => ReportError(eventType, t.Exception?.GetBaseException() ?? new InvalidOperationException("订阅者任务失败。")),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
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
