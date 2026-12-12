using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>
/// 开物工具集统一异常基类：在 <see cref="Exception"/> 之上补充两个定位信息——
/// <see cref="ErrorCode"/>（业务错误码）与 <see cref="OccurredAt"/>（本地发生时刻）。
/// 异常分类通过两条途径表达：<see cref="Exception"/> 的**类型本身**（各分类异常类型可直接 catch，
/// 如 <see cref="KwCommunicationException"/>）与业务场景维度（<see cref="KwBusinessException.Scenario"/>）。
/// <para>
/// 设计约定：本库既有 API 仍遵循 Try 语义与 BCL 参数校验约定（<see cref="ArgumentException"/> 系不替换），
/// 本异常体系供业务侧统一抛出/捕获/上报使用；第三方异常可用
/// <see cref="ExceptionExtensions.ToKwException"/> 包装归一化（自动映射到对应分类异常类型，原异常保留为
/// <see cref="Exception.InnerException"/>）。</para>
/// <para>支持二进制序列化（<see cref="GetObjectData"/>），WinForms 场景跨域/日志框架保存可完整还原错误码。</para>
/// </summary>
[Serializable]
public class KwException : Exception
{
    private const string ErrorCodeFieldName = "Kw.ErrorCode";
    private const string OccurredAtFieldName = "Kw.OccurredAtTicks";

    /// <summary>业务错误码（可空）；用于错误码表/多语言文案映射，格式由调用方约定（如 "COMM-1001"）。</summary>
    public string? ErrorCode { get; }

    /// <summary>异常发生时刻（本地时间，含时区）。</summary>
    public DateTimeOffset OccurredAt { get; }

    /// <summary>构造空异常（序列化/反序列化场景用）。</summary>
    public KwException()
    {
        OccurredAt = DateTimeOffset.Now;
    }

    /// <summary>用消息构造（无错误码）。</summary>
    public KwException(string message) : base(message)
    {
        OccurredAt = DateTimeOffset.Now;
    }

    /// <summary>用消息与内部异常构造（无错误码）。</summary>
    public KwException(string message, Exception innerException) : base(message, innerException)
    {
        OccurredAt = DateTimeOffset.Now;
    }

    /// <summary>完整构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwException(string message, string? errorCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        OccurredAt = DateTimeOffset.Now;
    }

    /// <summary>二进制反序列化构造（还原错误码/发生时刻）。</summary>
    protected KwException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
        ErrorCode = info.GetString(ErrorCodeFieldName);
        OccurredAt = new DateTimeOffset(info.GetInt64(OccurredAtFieldName), TimeSpan.Zero).ToLocalTime();
    }

    /// <summary>二进制序列化（额外写入错误码/发生时刻）。</summary>
    public override void GetObjectData(SerializationInfo info, StreamingContext context)
    {
        base.GetObjectData(info, context);
        info.AddValue(ErrorCodeFieldName, ErrorCode);
        info.AddValue(OccurredAtFieldName, OccurredAt.UtcTicks);
    }
}
}
