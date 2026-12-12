using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>文件与 IO 失败（磁盘、权限、路径错误等）。</summary>
[Serializable]
public class KwIOException : KwException
{
    /// <summary>构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwIOException(string message, string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
    }

    /// <summary>用消息与内部异常构造。</summary>
    public KwIOException(string message, Exception? innerException)
        : this(message, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwIOException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
    }
}
}
