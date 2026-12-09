using System;
using System.Threading;
using System.Threading.Tasks;
namespace KaiWu.Toolkit.Tracing
{
/// <summary>
/// 多线程/异步链路跟踪上下文（traceId）。
/// 基于 <see cref="AsyncLocal{T}"/>，traceId 自动跟随逻辑调用链跨线程与 await 流转——
/// 可把一条业务链路（定时器触发 → 后台任务 → UI 回调）产生的日志用同一个 ID 串起来。
/// <para>
/// 典型用法：在链路入口 <see cref="Begin"/> 开启作用域，随后任何线程/异步分支里读
/// <see cref="TraceId"/> 拼进日志；跨进程/消息队列场景可用 <see cref="Begin(string?)"/>
/// 恢复上游传入的 ID；入口兜底用 <see cref="BeginIfAbsent"/>（已有 ID 不覆盖）。
/// </para>
/// <para>
/// 注意：AsyncLocal 的值只从父上下文流向子上下文（子线程里设置不会回传父线程），
/// 因此请在链路入口处设置 ID，而不是在深层任务里。
/// </para>
/// </summary>
public static class TraceContext
{
    private static readonly AsyncLocal<string?> Current = new AsyncLocal<string?>();

    /// <summary>当前链路 ID；不在任何链路作用域内时为 null。</summary>
    public static string? TraceId => Current.Value;

    /// <summary>生成新的链路 ID（32 位小写十六进制 GUID，可用作消息头传递）。</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// 开启一段链路作用域：设置 traceId 并返回作用域句柄，Dispose 时恢复进入前的值（支持嵌套）。
    /// <paramref name="traceId"/> 为 null/空白时自动生成。
    /// </summary>
    public static IDisposable Begin(string? traceId = null)
    {
        var previous = Current.Value;
        Current.Value = string.IsNullOrWhiteSpace(traceId) ? NewId() : traceId!;
        return new Scope(previous);
    }

    /// <summary>仅当当前没有链路 ID 时才开启新作用域；已有 ID 时返回空作用域（不覆盖上游传入的 ID）。</summary>
    public static IDisposable BeginIfAbsent()
        => Current.Value is null ? Begin() : NullScope.Instance;

    private sealed class Scope : IDisposable
    {
        private string? _previous;
        private int _disposed;

        public Scope(string? previous) => _previous = previous;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return; // 重复 Dispose 安全：只恢复一次

            Current.Value = _previous;
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new NullScope();
        public void Dispose() { }
    }
}
}
