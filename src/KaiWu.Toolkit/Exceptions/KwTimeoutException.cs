using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>超时（等不到响应、锁等待超时等）。</summary>
[Serializable]
public class KwTimeoutException : KwException
{
    private const string ElapsedFieldName = "Kw.ElapsedMilliseconds";

    /// <summary>实际耗时（毫秒）；未知为 null。</summary>
    public long? ElapsedMilliseconds { get; }

    /// <summary>构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="elapsedMilliseconds">实际耗时毫秒（可空；传 null 表示未知）。不允许负值。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="elapsedMilliseconds"/> 为负值。
    /// 负值被拒绝是因为序列化以 -1 作 null 哨兵，允许负值会造成"显式 -1 往返后变 null"的恒等性破坏。</exception>
    public KwTimeoutException(string message, long? elapsedMilliseconds = null, string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
        if (elapsedMilliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds), elapsedMilliseconds, "耗时毫秒不允许为负值（未知请传 null）。");
        ElapsedMilliseconds = elapsedMilliseconds;
    }

    /// <summary>用消息与内部异常构造。</summary>
    public KwTimeoutException(string message, Exception? innerException)
        : this(message, null, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwTimeoutException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
        long value = info.GetInt64(ElapsedFieldName);
        ElapsedMilliseconds = value < 0 ? (long?)null : value;
    }

    /// <summary>二进制序列化（null 以 -1 存储）。</summary>
    public override void GetObjectData(SerializationInfo info, StreamingContext context)
    {
        base.GetObjectData(info, context);
        info.AddValue(ElapsedFieldName, ElapsedMilliseconds ?? -1L);
    }
}
}
