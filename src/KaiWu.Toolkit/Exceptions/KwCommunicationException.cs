using System;
using System.Runtime.Serialization;

namespace KaiWu.Toolkit.Exceptions
{
/// <summary>网络与设备通信失败。适用于 Socket/串口/HTTP 等链路错误，可附带对端地址辅助定位。</summary>
[Serializable]
public class KwCommunicationException : KwException
{
    private const string RemoteEndPointFieldName = "Kw.RemoteEndPoint";

    /// <summary>对端地址描述（可空，如 "192.168.0.10:502" 或 "COM3"）。</summary>
    public string? RemoteEndPoint { get; }

    /// <summary>构造。</summary>
    /// <param name="message">异常消息。</param>
    /// <param name="remoteEndPoint">对端地址描述（可空）。</param>
    /// <param name="errorCode">业务错误码（可空）。</param>
    /// <param name="innerException">内部异常（可空）。</param>
    public KwCommunicationException(string message, string? remoteEndPoint = null, string? errorCode = null, Exception? innerException = null)
        : base(message, errorCode, innerException)
    {
        RemoteEndPoint = remoteEndPoint;
    }

    /// <summary>用消息与内部异常构造。</summary>
    public KwCommunicationException(string message, Exception? innerException)
        : this(message, null, null, innerException)
    {
    }

    /// <summary>二进制反序列化构造。</summary>
    protected KwCommunicationException(SerializationInfo info, StreamingContext context) : base(info, context)
    {
        RemoteEndPoint = info.GetString(RemoteEndPointFieldName);
    }

    /// <summary>二进制序列化。</summary>
    public override void GetObjectData(SerializationInfo info, StreamingContext context)
    {
        base.GetObjectData(info, context);
        info.AddValue(RemoteEndPointFieldName, RemoteEndPoint);
    }
}
}
