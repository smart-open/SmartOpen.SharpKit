using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>参数与输入错误。用于业务输入校验失败；编程错误的参数校验请继续使用 BCL 的
/// <see cref="ArgumentException"/> 系。</summary>
[Serializable]
public class KwArgumentException : KwException
{
    private const string ParameterNameFieldName = "Kw.ParameterName";

    /// <summary>出错的参数名（可空，非参数场景为 null）。</summary>
    public string? ParameterName { get; }

    /// <summary>构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="parameterName">出错的参数名（可空）。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwArgumentException(string message, string? parameterName = null, string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
        ParameterName = parameterName;
    }

    /// <summary>用消息与内部异常构造。</summary>
    public KwArgumentException(string message, Exception? innerException)
        : this(message, null, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwArgumentException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
        ParameterName = info.GetString(ParameterNameFieldName);
    }

    /// <summary>二进制序列化。</summary>
    public override void GetObjectData(SerializationInfo info, StreamingContext context)
    {
        base.GetObjectData(info, context);
        info.AddValue(ParameterNameFieldName, ParameterName);
    }
}
}
