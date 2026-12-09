using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using KaiWu.Toolkit.EventBus;
// 测试命名空间为 KaiWu.Toolkit.Tests 时，裸名 EventBus 会优先解析为同名命名空间 → 用别名固定指向类
using EB = KaiWu.Toolkit.EventBus.EventBus;

namespace KaiWu.Toolkit.Tests
{
public class EventBusTests : IDisposable
{
    public EventBusTests() => EB.Clear();

    public void Dispose() => EB.Clear();

    private sealed class Alarm
    {
        public Alarm(string message) { Message = message; }
        public string Message { get; }
    }

    private sealed class Other
    {
        public Other(string message) { Message = message; }
        public string Message { get; }
    }

    private sealed class Stress { }

    [Fact]
    public async Task Publish_ConcurrentSubscribeUnsubscribe_NeverCorruptsRegistry()
    {
        // 回归锚定：Snapshot 必须与 Add/Remove 的 Dictionary 写互斥（锁外 TryGetValue 在并发写
        // 扩容时可能读到损坏桶结构——死循环/错桶）。Publish 与订阅/退订并发交错压力跑。
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();

        var writers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            try
            {
                for (var i = 0; i < 3000; i++)
                {
                    var token = EB.Subscribe<Stress>(_ => { });
                    EB.Unsubscribe<Stress>(_ => { }); // 按引用退订（token 的 handler 是独立 lambda）
                    token.Dispose();
                }
            }
            catch (Exception ex) { errors.Add(ex); }
        })).ToArray();

        var publishers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            try
            {
                for (var i = 0; i < 3000; i++)
                    EB.Publish(new Stress());
            }
            catch (Exception ex) { errors.Add(ex); }
        })).ToArray();

        await Task.WhenAll(writers.Concat(publishers));
        Assert.Empty(errors);
    }

    [Fact]
    public void Publish_InvokesAllSubscribers()
    {
        var received = new List<string>();
        using var first = EB.Subscribe<Alarm>(e => received.Add($"a:{e.Message}"));
        using var second = EB.Subscribe<Alarm>(e => received.Add($"b:{e.Message}"));

        EB.Publish(new Alarm("hello"));

        Assert.Equal(new[] { "a:hello", "b:hello" }, received);
    }

    [Fact]
    public async Task PublishAsync_AwaitsAllSubscribersInSubscriptionOrder()
    {
        var order = new List<string>();
        using var asyncToken = EB.SubscribeAsync<Alarm>(async e =>
        {
            await Task.Delay(10);
            order.Add($"async:{e.Message}");
        });
        using var syncToken = EB.Subscribe<Alarm>(e => order.Add($"sync:{e.Message}"));

        await EB.PublishAsync(new Alarm("x"));

        Assert.Equal(new[] { "async:x", "sync:x" }, order);
    }

    [Fact]
    public async Task PublishAsync_IsolatesSubscriberExceptionsAndReportsEach()
    {
        var errors = new List<Exception>();
        Action<EventBusErrorEventArgs> observer = args => errors.Add(args.Exception);
        EB.OnError += observer;
        try
        {
            using var badSync = EB.Subscribe<Alarm>(_ => throw new InvalidOperationException("boom"));
            using var good = EB.Subscribe<Alarm>(_ => { });
            using var badAsync = EB.SubscribeAsync<Alarm>(_ => throw new ApplicationException("async boom"));

            await EB.PublishAsync(new Alarm("x"));

            Assert.Equal(2, errors.Count);
            Assert.Contains(errors, e => e is InvalidOperationException);
            Assert.Contains(errors, e => e is ApplicationException);
        }
        finally
        {
            EB.OnError -= observer;
        }
    }

    [Fact]
    public void Publish_UsesSnapshot_NewSubscriberSkippedInCurrentRound()
    {
        var calls = 0;
        IDisposable? added = null;
        using var first = EB.Subscribe<Alarm>(_ =>
        {
            calls++;
            added ??= EB.Subscribe<Alarm>(__ => calls += 100);
        });

        EB.Publish(new Alarm("x"));

        Assert.Equal(1, calls);
        added?.Dispose();
    }

    [Fact]
    public void DisposeToken_UnsubscribesOnlyThatHandler()
    {
        var count = 0;
        using var first = EB.Subscribe<Alarm>(_ => count++);
        var second = EB.Subscribe<Alarm>(_ => count++);
        second.Dispose();

        EB.Publish(new Alarm("x"));

        Assert.Equal(1, count);
    }

    [Fact]
    public void Unsubscribe_ByHandlerReference_RemovesIt()
    {
        var count = 0;
        Action<Alarm> handler = _ => count++;
        using var token = EB.Subscribe(handler);

        EB.Unsubscribe(handler);
        EB.Publish(new Alarm("x"));

        Assert.Equal(0, count);
    }

    [Fact]
    public void Publish_NotifiesOnlyMatchingEventType()
    {
        var count = 0;
        using var token = EB.Subscribe<Other>(_ => count++);

        EB.Publish(new Alarm("x"));

        Assert.Equal(0, count);
    }

    [Fact]
    public void Publish_NullEvent_Throws()
    {
        using var token = EB.Subscribe<Alarm>(_ => { });
        Assert.Throws<ArgumentNullException>(() => EB.Publish<Alarm>(null!));
    }

    [Fact]
    public void Publish_FireAndForgetAsyncFaultIsReported()
    {
        var faultObserved = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? observedError = null;
        Action<EventBusErrorEventArgs> observer = args =>
        {
            observedError = args.Exception;
            faultObserved.TrySetResult(null); // 事件驱动等待：不依赖真实延时，CI 抖动免疫
        };
        EB.OnError += observer;
        try
        {
            using var token = EB.SubscribeAsync<Alarm>(async _ =>
            {
                await Task.Yield();
                throw new ApplicationException("late boom");
            });

            EB.Publish(new Alarm("x"));
            Assert.True(faultObserved.Task.Wait(5000), "异步订阅者故障未在 5s 内上报 OnError");

            Assert.Single(new[] { observedError }); // 仅一次上报
            Assert.IsType<ApplicationException>(observedError);
        }
        finally
        {
            EB.OnError -= observer;
        }
    }

    [Fact]
    public void ErrorObserverException_DoesNotBreakPublish()
    {
        Action<EventBusErrorEventArgs> observer = _ => throw new Exception("observer boom");
        EB.OnError += observer;
        try
        {
            var count = 0;
            using var bad = EB.Subscribe<Alarm>(_ => throw new InvalidOperationException());
            using var good = EB.Subscribe<Alarm>(_ => count++);

            EB.Publish(new Alarm("x"));

            Assert.Equal(1, count);
        }
        finally
        {
            EB.OnError -= observer;
        }
    }
}
}
