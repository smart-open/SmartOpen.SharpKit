using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using Xunit;
using KaiWu.Toolkit.EventBus;

namespace KaiWu.Toolkit.Tests
{
public class QueuedEventBusTests
{
    #region 队列实现本体

    public static TheoryData<IEventQueue> AllQueueImpls() => new TheoryData<IEventQueue>()
    {
        new BlockingCollectionEventQueue(),
        new ConcurrentQueueEventQueue(),
        new ChannelEventQueue()
    };

    [Theory]
    [MemberData(nameof(AllQueueImpls))]
    public async Task Queue_RoundTrip_ReturnsSameItem(IEventQueue queue)
    {
        var evt = new object();
        Assert.True(queue.TryEnqueue(evt));
        Assert.Same(evt, await queue.DequeueAsync());
    }

    [Theory]
    [MemberData(nameof(AllQueueImpls))]
    public async Task Queue_EmptyAfterDrain_EnqueueStillWorks(IEventQueue queue)
    {
        Assert.True(queue.TryEnqueue("a"));
        Assert.Equal("a", await queue.DequeueAsync());
        Assert.True(queue.TryEnqueue("b")); // 排空后仍可继续入队
        Assert.Equal("b", await queue.DequeueAsync());
    }

    [Fact]
    public async Task BlockingCollectionQueue_BoundedCapacity_Backpressure()
    {
        // 内部搬运通道仅容量 1（缓冲）：真实背压上限 ≈ BC 容量 2（+搬运中 1 条的瞬态）。
        // 泵线程搬运时序不可控，故不假设精确的失败点，只断言有界性本身
        using var queue = new BlockingCollectionEventQueue(boundedCapacity: 2);

        var enqueued = 0;
        while (enqueued < 10 && queue.TryEnqueue(enqueued)) // 先判上限再入队：enqueued==10 时不得再多入一条
            enqueued++;
        Assert.InRange(enqueued, 2, 5); // 有界生效：必在容量 ~ 2*容量+搬运瞬态内被截断

        var first = await queue.DequeueAsync(); // 消费一条
        Assert.NotNull(first);
        // BC 空位要等泵把积压搬入通道才出现（时序不定），故循环消费直至腾出空位
        for (var tries = 0; tries < 10 && !queue.TryEnqueue(99); tries++)
            await queue.DequeueAsync();
        Assert.True(queue.TryEnqueue(99));
    }

    [Fact]
    public void ChannelQueue_BoundedCapacity_Backpressure()
    {
        using var queue = new ChannelEventQueue(boundedCapacity: 1);

        Assert.True(queue.TryEnqueue(1));
        Assert.False(queue.TryEnqueue(2));
    }

    [Fact]
    public void ConcurrentQueueQueue_AfterDispose_RejectsEnqueue()
    {
        var queue = new ConcurrentQueueEventQueue();
        queue.Dispose();
        Assert.False(queue.TryEnqueue(1));
    }

    [Fact]
    public void BlockingCollectionQueue_InvalidCapacity_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new BlockingCollectionEventQueue(0));

    [Fact]
    public void ChannelQueue_InvalidCapacity_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ChannelEventQueue(0));

    [Fact]
    public async Task Queue_AfterDispose_DequeueReturnsNull()
    {
        var channelQueue = new ChannelEventQueue();
        channelQueue.Dispose();
        Assert.Null(await channelQueue.DequeueAsync());

        var blockingQueue = new BlockingCollectionEventQueue(4);
        blockingQueue.Dispose();
        Assert.Null(await blockingQueue.DequeueAsync());
    }

    #endregion

    #region QueuedEventBus

    private sealed class AlarmEvent
    {
        public AlarmEvent(string message, int level) { Message = message; Level = level; }
        public string Message { get; }
        public int Level { get; }
    }

    [Fact]
    public async Task QueuedEventBus_Publish_DispatchesInBackground()
    {
        var received = new TaskCompletionSource<AlarmEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bus = new QueuedEventBus();
        using var token = bus.Subscribe<AlarmEvent>(evt => received.TrySetResult(evt));

        Assert.True(bus.Publish(new AlarmEvent("超温", 2)));

        var winner = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(received.Task, winner); // 5 秒内必须收到
        Assert.Equal("超温", (await received.Task).Message);
    }

    [Fact]
    public async Task QueuedEventBus_PreservesOrder()
    {
        var results = new List<int>();
        var done = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var bus = new QueuedEventBus();
        using var token = bus.Subscribe<int>(m =>
        {
            results.Add(m);
            if (results.Count == 100)
                done.TrySetResult(null);
        });

        for (var i = 0; i < 100; i++)
            Assert.True(bus.Publish(i));

        Assert.True(done.Task.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(Enumerable.Range(0, 100), results); // 单后台线程 → 顺序保证
    }

    [Fact]
    public async Task QueuedEventBus_HandlerException_ReportsOnErrorWithoutBreakingChain()
    {
        var error = new TaskCompletionSource<EventBusErrorEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var bus = new QueuedEventBus();
        bus.OnError += e => error.TrySetResult(e);
        var badToken = bus.Subscribe<string>(_ => throw new InvalidOperationException("boom"));
        var goodToken = bus.Subscribe<string>(_ => second.TrySetResult(null));

        Assert.True(bus.Publish("evt"));

        var winner = await Task.WhenAny(error.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(error.Task, winner);
        var reported = await error.Task;
        Assert.IsType<InvalidOperationException>(reported.Exception);
        Assert.Equal(typeof(string), reported.EventType);

        Assert.True(second.Task.Wait(TimeSpan.FromSeconds(5))); // 后续订阅者不受影响
        badToken.Dispose();
        goodToken.Dispose();
    }

    [Fact]
    public async Task QueuedEventBus_AsyncSubscriber_Works()
    {
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bus = new QueuedEventBus();
        using var token = bus.SubscribeAsync<string>(async m =>
        {
            await Task.Yield();
            received.TrySetResult(m);
        });

        Assert.True(bus.Publish("async-evt"));
        Assert.True(received.Task.Wait(TimeSpan.FromSeconds(5))); Assert.Equal("async-evt", received.Task.Result);
    }

    [Fact]
    public async Task QueuedEventBus_Unsubscribe_StopsDelivery()
    {
        var bus = new QueuedEventBus();
        var received = new List<string>();
        var token = bus.Subscribe<string>(received.Add);
        token.Dispose();

        bus.Publish("after-unsub");
        await bus.DisposeAsync(); // Dispose 等待队列分发完毕

        Assert.Empty(received);
    }

    [Fact]
    public async Task QueuedEventBus_NullPublish_Throws()
    {
        await using var bus = new QueuedEventBus();
        Assert.Throws<ArgumentNullException>(() => bus.Publish((AlarmEvent)null!));
    }

    [Fact]
    public async Task QueuedEventBus_WorksWithInjectedBlockingQueue()
    {
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bus = new QueuedEventBus(new BlockingCollectionEventQueue(boundedCapacity: 100));
        using var token = bus.Subscribe<string>(m => received.TrySetResult(m));

        Assert.True(bus.Publish("via-blocking"));
        Assert.True(received.Task.Wait(TimeSpan.FromSeconds(5))); Assert.Equal("via-blocking", received.Task.Result);
    }

    [Fact]
    public async Task QueuedEventBus_DisposeIsSafeWhenNoSubscribers()
    {
        var bus = new QueuedEventBus();
        bus.Publish("orphan"); // 无订阅者，队列中只有该事件
        await bus.DisposeAsync(); // 应正常退出，不悬挂
    }

    [Fact]
    public async Task QueuedEventBus_PendingEventsProcessedBeforeDispose()
    {
        var counter = 0;
        var bus = new QueuedEventBus();
        using var token = bus.Subscribe<int>(_ => Interlocked.Increment(ref counter));

        for (var i = 0; i < 50; i++)
            bus.Publish(i);

        await bus.DisposeAsync(); // Dispose 语义：存量事件全部处理完才退出
        Assert.Equal(50, counter);
    }

    [Fact]
    public void QueuedEventBus_DefaultQueue_IsChannel()
    {
        // 默认构造走推荐方案（Channel），间接验证：默认构造可用且能正常收发
        var bus = new QueuedEventBus();
        Assert.True(bus.Publish("ping"));
        bus.Dispose();
    }

    /// <summary>缺陷队列：DequeueAsync 恒抛 InvalidOperationException（模拟实现缺陷，而非任何已知的关闭信号）。</summary>
    private sealed class FaultingQueue : IEventQueue
    {
        public bool TryEnqueue(object item) => true;
        public ValueTask<object?> DequeueAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("模拟队列实现缺陷。");
        public void Dispose() { }
    }

    [Fact]
    public async Task QueuedEventBus_FaultingQueue_ReportsOnError_BeforeLoopExit()
    {
        // 回归锚定（历史缺陷：消费循环把 InvalidOperationException 等实现缺陷异常当关闭信号——
        // 后台分发线程静默死亡且不上报 OnError，事件全部滞留无人分发）：
        // 实现缺陷异常必须先经 OnError 留痕，再退出消费循环
        var faultObserved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var bus = new QueuedEventBus(new FaultingQueue());
        bus.OnError += e =>
        {
            if (e.Exception.Message.Contains("模拟队列实现缺陷"))
                faultObserved.TrySetResult(true);
        };

        Assert.True(faultObserved.Task.Wait(5000), "队列实现缺陷异常未在 5s 内上报 OnError");

        // 消费循环退出后总线仍须安全可关闭（Dispose 不悬挂、不抛）
        await bus.DisposeAsync();
    }

    #endregion
}
}
