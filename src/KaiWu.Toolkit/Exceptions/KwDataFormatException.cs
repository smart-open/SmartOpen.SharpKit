using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>数据格式错误（解析失败、类型转换失败、JSON 畸形等）。</summary>
[Serializable]
public class KwDataFormatException : KwException
{
    /// <summary>构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwDataFormatException(string message, string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
    }

    /// <summary>用消息与内部异常构造。</summary>
    public KwDataFormatException(string message, Exception? innerException)
        : this(message, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwDataFormatException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
    }
}
}
