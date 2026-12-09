using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
namespace KaiWu.Toolkit.EventBus
{
/// <summary>
/// 后台事件队列抽象。三种实现可互换注入到 <see cref="QueuedEventBus"/>：
/// <list type="bullet">
/// <item><see cref="BlockingCollectionEventQueue"/>：容量受限，自带背压，语义直白（传统/迁移场景）</item>
/// <item><see cref="ConcurrentQueueEventQueue"/>：纯异步无界，性能极高</item>
/// <item><see cref="ChannelEventQueue"/>：System.Threading.Channels（推荐）</item>
/// </list>
/// </summary>
public interface IEventQueue : IDisposable
{
    /// <summary>
    /// 尝试入队一条事件；有界队列已满或队列已关闭（<see cref="IDisposable.Dispose"/> 之后）时返回 false，
    /// 不抛异常（无界实现的未关闭状态总是 true）。
    /// </summary>
    bool TryEnqueue(object item);

    /// <summary>异步取出一条事件；队列完成/取消/关闭后返回 null（消费循环据此退出）。</summary>
    ValueTask<object?> DequeueAsync(CancellationToken cancellationToken = default);
}
}
