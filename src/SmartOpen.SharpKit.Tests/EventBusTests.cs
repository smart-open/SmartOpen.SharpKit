using SmartOpen.SharpKit.EventBus;

namespace SharpKit.Tests;

public class EventBusTests : IDisposable
{
    public EventBusTests() => EventBus.Clear();

    public void Dispose() => EventBus.Clear();

    private sealed record Alarm(string Message);

    private sealed record Other(string Message);

    [Fact]
    public void Publish_InvokesAllSubscribers()
    {
        var received = new List<string>();
        using var first = EventBus.Subscribe<Alarm>(e => received.Add($"a:{e.Message}"));
        using var second = EventBus.Subscribe<Alarm>(e => received.Add($"b:{e.Message}"));

        EventBus.Publish(new Alarm("hello"));

        Assert.Equal(new[] { "a:hello", "b:hello" }, received);
    }

    [Fact]
    public async Task PublishAsync_AwaitsAllSubscribersInSubscriptionOrder()
    {
        var order = new List<string>();
        using var asyncToken = EventBus.SubscribeAsync<Alarm>(async e =>
        {
            await Task.Delay(10);
            order.Add($"async:{e.Message}");
        });
        using var syncToken = EventBus.Subscribe<Alarm>(e => order.Add($"sync:{e.Message}"));

        await EventBus.PublishAsync(new Alarm("x"));

        Assert.Equal(new[] { "async:x", "sync:x" }, order);
    }

    [Fact]
    public async Task PublishAsync_IsolatesSubscriberExceptionsAndReportsEach()
    {
        var errors = new List<Exception>();
        Action<EventBusErrorEventArgs> observer = args => errors.Add(args.Exception);
        EventBus.OnError += observer;
        try
        {
            using var badSync = EventBus.Subscribe<Alarm>(_ => throw new InvalidOperationException("boom"));
            using var good = EventBus.Subscribe<Alarm>(_ => { });
            using var badAsync = EventBus.SubscribeAsync<Alarm>(_ => throw new ApplicationException("async boom"));

            await EventBus.PublishAsync(new Alarm("x"));

            Assert.Equal(2, errors.Count);
            Assert.Contains(errors, e => e is InvalidOperationException);
            Assert.Contains(errors, e => e is ApplicationException);
        }
        finally
        {
            EventBus.OnError -= observer;
        }
    }

    [Fact]
    public void Publish_UsesSnapshot_NewSubscriberSkippedInCurrentRound()
    {
        var calls = 0;
        IDisposable? added = null;
        using var first = EventBus.Subscribe<Alarm>(_ =>
        {
            calls++;
            added ??= EventBus.Subscribe<Alarm>(__ => calls += 100);
        });

        EventBus.Publish(new Alarm("x"));

        Assert.Equal(1, calls);
        added?.Dispose();
    }

    [Fact]
    public void DisposeToken_UnsubscribesOnlyThatHandler()
    {
        var count = 0;
        using var first = EventBus.Subscribe<Alarm>(_ => count++);
        var second = EventBus.Subscribe<Alarm>(_ => count++);
        second.Dispose();

        EventBus.Publish(new Alarm("x"));

        Assert.Equal(1, count);
    }

    [Fact]
    public void Unsubscribe_ByHandlerReference_RemovesIt()
    {
        var count = 0;
        Action<Alarm> handler = _ => count++;
        using var token = EventBus.Subscribe(handler);

        EventBus.Unsubscribe(handler);
        EventBus.Publish(new Alarm("x"));

        Assert.Equal(0, count);
    }

    [Fact]
    public void Publish_NotifiesOnlyMatchingEventType()
    {
        var count = 0;
        using var token = EventBus.Subscribe<Other>(_ => count++);

        EventBus.Publish(new Alarm("x"));

        Assert.Equal(0, count);
    }

    [Fact]
    public void Publish_NullEvent_Throws()
    {
        using var token = EventBus.Subscribe<Alarm>(_ => { });
        Assert.Throws<ArgumentNullException>(() => EventBus.Publish<Alarm>(null!));
    }

    [Fact]
    public async Task Publish_FireAndForgetAsyncFaultIsReported()
    {
        var errors = new List<Exception>();
        Action<EventBusErrorEventArgs> observer = args => errors.Add(args.Exception);
        EventBus.OnError += observer;
        try
        {
            using var token = EventBus.SubscribeAsync<Alarm>(async _ =>
            {
                await Task.Yield();
                throw new ApplicationException("late boom");
            });

            EventBus.Publish(new Alarm("x"));
            await Task.Delay(100);

            Assert.Single(errors);
            Assert.IsType<ApplicationException>(errors[0]);
        }
        finally
        {
            EventBus.OnError -= observer;
        }
    }

    [Fact]
    public void ErrorObserverException_DoesNotBreakPublish()
    {
        Action<EventBusErrorEventArgs> observer = _ => throw new Exception("observer boom");
        EventBus.OnError += observer;
        try
        {
            var count = 0;
            using var bad = EventBus.Subscribe<Alarm>(_ => throw new InvalidOperationException());
            using var good = EventBus.Subscribe<Alarm>(_ => count++);

            EventBus.Publish(new Alarm("x"));

            Assert.Equal(1, count);
        }
        finally
        {
            EventBus.OnError -= observer;
        }
    }
}
