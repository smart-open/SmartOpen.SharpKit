using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>业务操作失败（操作前置条件不满足、设备动作失败等非参数类业务错误）。</summary>
[Serializable]
public class KwOperationException : KwException
{
    /// <summary>构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwOperationException(string message, string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
    }

    /// <summary>用消息与内部异常构造。</summary>
    public KwOperationException(string message, Exception? innerException)
        : this(message, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwOperationException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
    }
}
}
