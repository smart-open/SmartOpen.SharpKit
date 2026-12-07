namespace SmartOpen.SharpKit.EventBus;

/// <summary>
/// 订阅者执行失败时的诊断信息。
/// </summary>
public sealed class EventBusErrorEventArgs : EventArgs
{
    public EventBusErrorEventArgs(Type eventType, Exception exception)
    {
        EventType = eventType ?? throw new ArgumentNullException(nameof(eventType));
        Exception = exception ?? throw new ArgumentNullException(nameof(exception));
    }

    /// <summary>发布中的事件类型。</summary>
    public Type EventType { get; }

    /// <summary>订阅者抛出的原始异常。</summary>
    public Exception Exception { get; }
}
