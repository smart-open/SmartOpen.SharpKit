using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>
/// 统一异常处理辅助：任意异常归一化到对应分类异常类型（<see cref="ToKwException"/>）、
/// 根因提取（<see cref="GetRoot"/>/<see cref="GetRootMessage"/>）、详细信息拼装（<see cref="ToDetailedString"/>）
/// 与 Try 语义执行（<see cref="TryRun(Action,out KwException)"/>）。
/// <para>所有方法线程安全、幂等；null 输入抛 <see cref="ArgumentNullException"/>（编程错误尽早暴露）。</para>
/// </summary>
public static class ExceptionExtensions
{
    /// <summary>
    /// 把任意异常归一化为对应分类异常类型：已是 <see cref="KwException"/> 则原样返回（不重复包装）；
    /// 否则按异常类型映射到最贴近的分类异常（如 SocketException → <see cref="KwCommunicationException"/>、
    /// IOException → <see cref="KwIOException"/>、FormatException → <see cref="KwDataFormatException"/>），
    /// 原异常保留为 <see cref="Exception.InnerException"/>，消息沿用原异常消息。
    /// 映射表见 <see cref="CreateCategorized"/>；未识别的类型返回基类 <see cref="KwException"/>。
    /// </summary>
    /// <param name="exception">原异常。</param>
    /// <param name="errorCode">业务错误码（可空；原异常已是 KwException 时忽略）。</param>
    public static KwException ToKwException(this Exception exception, string? errorCode = null)
    {
        if (exception is null) throw new ArgumentNullException(nameof(exception));
        if (exception is KwException kw) return kw;

        return CreateCategorized(exception, errorCode);
    }

    /// <summary>沿内部异常链取最内层的根异常（循环引用安全；自身无内部异常时返回自身）。</summary>
    public static Exception GetRoot(this Exception exception)
    {
        if (exception is null) throw new ArgumentNullException(nameof(exception));

        var seen = new HashSet<Exception>();
        Exception current = exception;
        while (current.InnerException != null && seen.Add(current))
            current = current.InnerException;
        return current;
    }

    /// <summary>取根异常的消息（等价 <see cref="GetRoot"/> 后取 <see cref="Exception.Message"/>；根节点为
    /// AggregateException 壳（"One or more errors occurred."）时取其首个内部异常消息）。</summary>
    public static string GetRootMessage(this Exception exception)
    {
        Exception root = exception.GetRoot();
        string message = root.Message;
        // 判定对象用 root 而非原始异常：壳可能出现在链中任一节点（如被 KwException 包装后位于根）
        if (string.Equals(message, "One or more errors occurred.", StringComparison.Ordinal)
            && root is AggregateException aggregate && aggregate.InnerExceptions.Count > 0)
        {
            return aggregate.InnerExceptions[0].Message;
        }
        return message;
    }

    /// <summary>
    /// 拼装可直接落日志/上报的详细信息（多行）：类型、业务场景（业务异常时）、错误码、发生时间、消息、
    /// 内部异常链（逐级缩进）与堆栈（仅最外层）。<paramref name="includeStackTrace"/> 设为 false 时
    /// 省略堆栈（用于用户可见提示等轻量场景）。
    /// </summary>
    public static string ToDetailedString(this Exception exception, bool includeStackTrace = true)
    {
        if (exception is null) throw new ArgumentNullException(nameof(exception));

        var builder = new StringBuilder();
        DateTimeOffset occurredAt = exception is KwException kw ? kw.OccurredAt : DateTimeOffset.Now;
        string errorCode = exception is KwException withCode && withCode.ErrorCode != null ? withCode.ErrorCode : "-";
        string scenarioText = exception is KwBusinessException business
            ? $" 场景={business.Scenario}" + (business.ScenarioDetail != null ? $"({business.ScenarioDetail})" : string.Empty)
            : string.Empty;

        builder.Append('[').Append(exception.GetType().Name).Append(']')
               .Append(scenarioText)
               .Append(" 错误码=").Append(errorCode)
               .Append(" 时间=").AppendLine(occurredAt.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
        builder.Append("消息: ").AppendLine(exception.Message);

        Exception inner = exception.InnerException;
        int depth = 1;
        var seen = new HashSet<Exception> { exception };
        while (inner != null && seen.Add(inner))
        {
            builder.Append(new string(' ', depth * 2)).Append("↳ [").Append(inner.GetType().Name).Append("] ")
                   .AppendLine(inner.Message);
            inner = inner.InnerException;
            depth++;
        }

        // AggregateException 的第 2..N 个分支（InnerException 属性只暴露首个）逐行补出，防多分支信息丢失
        if (exception is AggregateException aggregateRoot)
        {
            for (int i = 1; i < aggregateRoot.InnerExceptions.Count; i++)
            {
                Exception branch = aggregateRoot.InnerExceptions[i];
                if (!seen.Add(branch))
                    continue;
                builder.Append(new string(' ', depth * 2)).Append("↳ [").Append(branch.GetType().Name).Append("] ")
                       .AppendLine(branch.Message);
            }
        }

        if (includeStackTrace && !string.IsNullOrEmpty(exception.StackTrace))
            builder.Append("堆栈:").AppendLine().Append(exception.StackTrace);

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// Try 语义执行无返回值操作：成功返回 true（<paramref name="error"/> 为 null）；
    /// 失败返回 false，异常经 <see cref="ToKwException"/> 归一化（不抛出、不吞日志——需要记录请对
    /// <paramref name="error"/> 自行处理）。
    /// </summary>
    public static bool TryRun(Action action, out KwException? error)
    {
        if (action is null) throw new ArgumentNullException(nameof(action));

        try
        {
            action();
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.ToKwException();
            return false;
        }
    }

    /// <summary>
    /// Try 语义执行有返回值操作：成功返回 true 且 <paramref name="result"/> 为返回值；
    /// 失败返回 false，<paramref name="result"/> 为 <c>default(TResult)</c>，异常经
    /// <see cref="ToKwException"/> 归一化（不抛出）。
    /// </summary>
    public static bool TryRun<TResult>(Func<TResult> func, out TResult result, out KwException? error)
    {
        if (func is null) throw new ArgumentNullException(nameof(func));

        try
        {
            result = func();
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            result = default!;
            error = ex.ToKwException();
            return false;
        }
    }

    /// <summary>
    /// BCL/第三方异常 → 分类异常类型映射（<see cref="ToKwException"/> 的映射表）：
    /// 按类型匹配最贴近的分类异常，未识别的类型返回基类。
    /// </summary>
    private static KwException CreateCategorized(Exception exception, string? errorCode)
    {
        string message = exception.Message;

        switch (exception)
        {
            case ArgumentNullException argumentNull:
                return new KwArgumentException(message, parameterName: argumentNull.ParamName, errorCode: errorCode, innerException: exception);

            case ArgumentException _:
                return new KwArgumentException(message, errorCode: errorCode, innerException: exception);

            case TimeoutException _:
                return new KwTimeoutException(message, errorCode: errorCode, innerException: exception);

            case SocketException _:
            case WebException _:
            case HttpRequestException _:
                return new KwCommunicationException(message, errorCode: errorCode, innerException: exception);

            case IOException _:
            case UnauthorizedAccessException _:
                return new KwIOException(message, errorCode: errorCode, innerException: exception);

            case FormatException _:
            case InvalidCastException _:
            case OverflowException _:
            case JsonException _:
                return new KwDataFormatException(message, errorCode: errorCode, innerException: exception);

            case CryptographicException _:
            case SecurityException _:
                return new KwSecurityException(message, errorCode: errorCode, innerException: exception);

            case SynchronizationLockException _:
            case SemaphoreFullException _:
                return new KwConcurrencyException(message, errorCode: errorCode, innerException: exception);

            case InvalidOperationException _:
            case NotImplementedException _:
                return new KwOperationException(message, errorCode: errorCode, innerException: exception);

            default:
                return new KwException(message, errorCode, exception);
        }
    }
}
}
