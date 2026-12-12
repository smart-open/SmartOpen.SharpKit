using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>配置错误（配置项缺失、取值非法、配置文件损坏等）。</summary>
[Serializable]
public class KwConfigurationException : KwException
{
    /// <summary>构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwConfigurationException(string message, string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
    }

    /// <summary>用消息与内部异常构造。</summary>
    public KwConfigurationException(string message, Exception? innerException)
        : this(message, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwConfigurationException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
    }
}
}
