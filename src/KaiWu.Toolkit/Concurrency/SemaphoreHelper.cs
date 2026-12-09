using System;
using System.Threading;
using System.Threading.Tasks;
namespace KaiWu.Toolkit.Concurrency
{
/// <summary>
/// 带超时保护的信号量获取扩展：工控网络卡死、设备无响应时防止永久锁死。
/// </summary>
public static class SemaphoreHelper
{
    /// <summary>
    /// 尝试在超时时间内获取信号量；成功返回释放句柄（Dispose 即释放），超时返回 null（不阻塞、不抛异常）。
    /// 注意：<paramref name="cancellationToken"/> 触发时抛 <see cref="OperationCanceledException"/>（取消是控制信号，不吞）。
    /// </summary>
    public static async Task<IDisposable?> TryAcquireAsync(
        this SemaphoreSlim semaphore, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (semaphore is null) throw new ArgumentNullException(nameof(semaphore));
        return await semaphore.WaitAsync(timeout, cancellationToken).ConfigureAwait(false)
            ? new Releaser(semaphore)
            : null;
    }

    /// <summary>
    /// 获取信号量；超时抛 <see cref="TimeoutException"/>（适合必须拿到锁否则跳过本次周期的场景用 Try 版本）。
    /// </summary>
    public static async Task<IDisposable> AcquireAsync(
        this SemaphoreSlim semaphore, TimeSpan timeout, CancellationToken cancellationToken = default)
        => await semaphore.TryAcquireAsync(timeout, cancellationToken).ConfigureAwait(false)
           ?? throw new TimeoutException($"获取信号量超时（{timeout.TotalMilliseconds:F0} ms），可能存在资源死锁或网络卡死。");

    private sealed class Releaser : IDisposable
    {
        private SemaphoreSlim? _semaphore;
        private int _disposed;

        public Releaser(SemaphoreSlim semaphore) => _semaphore = semaphore;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return; // 重复 Dispose 只释放一次
            var s = Interlocked.Exchange(ref _semaphore, null);
            if (s is null)
                return;
            try
            {
                s.Release();
            }
            catch (ObjectDisposedException)
            {
                // 信号量被外部提前释放：Dispose 不抛异常（惯例）
            }
        }
    }
}
}
