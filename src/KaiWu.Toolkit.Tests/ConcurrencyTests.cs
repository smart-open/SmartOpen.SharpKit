using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using KaiWu.Toolkit.Concurrency;

namespace KaiWu.Toolkit.Tests
{
public class ConcurrencyTests
{
    #region AsyncWorkerQueue<T>

    [Fact]
    public async Task WorkerQueue_Processes_InOrder()
    {
        var results = new List<int>();
        await using var queue = new AsyncWorkerQueue<int>(async item =>
        {
            await Task.Yield();
            lock (results) results.Add(item);
        });

        for (var i = 0; i < 50; i++)
            Assert.True(queue.TryEnqueue(i));

        await queue.DisposeAsync(); // 关闭语义：存量全部处理完
        Assert.Equal(Enumerable.Range(0, 50), results); // 单消费者 → 顺序保证
    }

    [Fact]
    public async Task WorkerQueue_HandlerException_Reported_QueueContinues()
    {
        var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var processed = 0;
        await using var queue = new AsyncWorkerQueue<int>(_ =>
        {
            var current = Interlocked.Increment(ref processed);
            if (current == 1)
                throw new InvalidOperationException("处理失败");
            return Task.CompletedTask;
        }, onError: ex => error.TrySetResult(ex));

        Assert.True(queue.TryEnqueue(1)); // 会抛异常
        Assert.True(error.Task.Wait(TimeSpan.FromSeconds(5))); var reported = error.Task.Result;
        Assert.IsType<InvalidOperationException>(reported);

        Assert.True(queue.TryEnqueue(2)); // 异常后队列继续工作
        await queue.DisposeAsync();
        Assert.Equal(2, processed);
    }

    [Fact]
    public async Task WorkerQueue_BoundedCapacity_Backpressure()
    {
        // 确定性背压测试：先等消费者取出 item1 并阻塞在处理器上，再填满通道
        var started = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var queue = new AsyncWorkerQueue<int>(item =>
        {
            if (item == 1)
                started.TrySetResult(null);
            return gate.Task;
        }, boundedCapacity: 2);

        try
        {
            Assert.True(queue.TryEnqueue(1));
            Assert.True(started.Task.Wait(TimeSpan.FromSeconds(5))); // 消费者已读走 item1，正阻塞

            Assert.True(queue.TryEnqueue(2));
            Assert.True(queue.TryEnqueue(3));   // 通道满（容量 2：item2 + item3）
            Assert.False(queue.TryEnqueue(4));  // 背压
        }
        finally
        {
            gate.TrySetResult(null); // 无论断言成败都释放，保证 DisposeAsync 正常退出
        }
    }

    [Fact]
    public async Task WorkerQueue_EnqueueAsync_WaitsForCapacity()
    {
        var started = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var queue = new AsyncWorkerQueue<int>(item =>
        {
            if (item == 1)
                started.TrySetResult(null);
            return gate.Task;
        }, boundedCapacity: 2);

        try
        {
            Assert.True(queue.TryEnqueue(1));
            Assert.True(started.Task.Wait(TimeSpan.FromSeconds(5))); // 消费者阻塞在 item1 处理器上

            Assert.True(queue.TryEnqueue(2));
            Assert.True(queue.TryEnqueue(3));  // 通道满
            var enqueueTask = queue.EnqueueAsync(4); // 满 → 挂起等待空位
            await Task.Delay(50);
            Assert.False(enqueueTask.IsCompleted);

            gate.TrySetResult(null); // 释放 → item1 处理完 → 空位出现 → enqueueTask 完成
            Assert.True(enqueueTask.Wait(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            gate.TrySetResult(null);
        }
    }

    #endregion

    #region SemaphoreHelper

    [Fact]
    public async Task TryAcquire_ThenTimeout_ReturnsNull()
    {
        using var semaphore = new SemaphoreSlim(1, 1);
        using var first = await semaphore.TryAcquireAsync(TimeSpan.FromSeconds(1));
        Assert.NotNull(first);

        var second = await semaphore.TryAcquireAsync(TimeSpan.FromMilliseconds(100)); // 被占 → 超时
        Assert.Null(second);
    }

    [Fact]
    public async Task AcquireAsync_Timeout_ThrowsTimeoutException()
    {
        using var semaphore = new SemaphoreSlim(1, 1);
        using var held = await semaphore.AcquireAsync(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<TimeoutException>(
            () => semaphore.AcquireAsync(TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task Releaser_DoubleDispose_ReleasesOnlyOnce()
    {
        using var semaphore = new SemaphoreSlim(1, 1);
        var releaser = await semaphore.TryAcquireAsync(TimeSpan.FromSeconds(1));
        Assert.NotNull(releaser);

        releaser!.Dispose();
        releaser.Dispose(); // 第二次 Dispose 不应再 Release

        Assert.Equal(1, semaphore.CurrentCount); // 只释放了一次
        Assert.NotNull(await semaphore.TryAcquireAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task ReleasedSemaphore_CanBeAcquiredAgain()
    {
        using var semaphore = new SemaphoreSlim(1, 1);
        for (var i = 0; i < 3; i++)
        {
            var releaser = await semaphore.TryAcquireAsync(TimeSpan.FromSeconds(1));
            Assert.NotNull(releaser);
            releaser!.Dispose();
        }
    }

    #endregion
}
}
