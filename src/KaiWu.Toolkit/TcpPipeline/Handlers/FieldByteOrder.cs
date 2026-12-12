namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>长度字段字节序（<see cref="LengthFieldFrameDecoder"/>/<see cref="LengthFieldEncoder"/> 使用）。</summary>
public enum FieldByteOrder
{
    /// <summary>大端（网络字节序，多数工业协议）。</summary>
    BigEndian = 0,

    /// <summary>小端（x86 常见）。</summary>
    LittleEndian = 1
}
}
