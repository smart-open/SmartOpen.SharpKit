using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KaiWu.Toolkit.Exceptions;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 长度字段拆包解码器（粘包/半包处理，对标 Netty LengthFieldBasedFrameDecoder 的常用形态）：
/// 报文 = [长度字段][净荷]，长度字段值 = 紧随其后的净荷字节数（无附加调整量）。
/// 凑齐完整帧后输出 byte[]（默认剥掉长度字段，只输出净荷）。有内部累积缓冲，
/// **一个客户端实例独享一个实例，不可共享/复用**。
/// 注意：<paramref name="stripLengthField"/> = true 时 [0, lengthFieldOffset + lengthFieldSize) 整段剥离
///（含魔数等固定头）；若需保留魔数请传 false（输出完整帧自行解析），与 Netty 的独立 initialBytesToStrip 语义不同。
/// 长度字段值 = 0 为合法输入，输出空帧 byte[0]。
/// </summary>
public sealed class LengthFieldFrameDecoder : ChannelHandlerAdapter
{
    private readonly List<byte> _buffer = new List<byte>();
    private readonly int _lengthFieldSize;
    private readonly FieldByteOrder _byteOrder;
    private readonly int _lengthFieldOffset;
    private readonly bool _stripLengthField;
    private readonly int _maxFrameLength;

    /// <summary>构造长度字段拆包解码器。</summary>
    /// <param name="lengthFieldSize">长度字段宽度（1/2/4 字节，无符号），默认 2。</param>
    /// <param name="byteOrder">长度字段字节序，默认大端。</param>
    /// <param name="lengthFieldOffset">长度字段在帧内的起始偏移（默认 0；前面若有魔数等固定头可调大）。</param>
    /// <param name="stripLengthField">输出帧是否剥掉长度字段（true 只输出净荷，false 输出完整帧），默认 true。</param>
    /// <param name="maxFrameLength">帧总长上限（字节），超限抛 <see cref="KwDataFormatException"/>，默认 64KB。</param>
    public LengthFieldFrameDecoder(int lengthFieldSize = 2,
        FieldByteOrder byteOrder = FieldByteOrder.BigEndian,
        int lengthFieldOffset = 0,
        bool stripLengthField = true,
        int maxFrameLength = 64 * 1024)
    {
        if (lengthFieldSize != 1 && lengthFieldSize != 2 && lengthFieldSize != 4)
            throw new ArgumentOutOfRangeException(nameof(lengthFieldSize), lengthFieldSize, "长度字段宽度只支持 1/2/4 字节。");
        if (lengthFieldOffset < 0)
            throw new ArgumentOutOfRangeException(nameof(lengthFieldOffset), lengthFieldOffset, "长度字段偏移不能为负。");
        if (maxFrameLength < lengthFieldOffset + lengthFieldSize)
            throw new ArgumentOutOfRangeException(nameof(maxFrameLength), maxFrameLength, "帧长上限必须容纳长度字段本身。");

        _lengthFieldSize = lengthFieldSize;
        _byteOrder = byteOrder;
        _lengthFieldOffset = lengthFieldOffset;
        _stripLengthField = stripLengthField;
        _maxFrameLength = maxFrameLength;
    }

    /// <inheritdoc/>
    public override async Task OnReadAsync(IHandlerContext ctx, object message)
    {
        if (!(message is byte[] chunk))
        {
            await ctx.FireNextAsync(message).ConfigureAwait(false);
            return;
        }

        _buffer.AddRange(chunk);
        int headerLength = _lengthFieldOffset + _lengthFieldSize;

        while (true)
        {
            if (_buffer.Count < headerLength)
                break;

            long payloadLength = ReadLengthField();
            // 全程 long 比较：4 字节字段读到 0xFFFFFFFF 等极端值时先按上限拦截，避免 (int) 截断为 -1 绕过保护
            long totalLengthLong = headerLength + payloadLength;
            if (totalLengthLong > _maxFrameLength)
            {
                _buffer.Clear(); // 协议错位后缓冲区数据不可恢复，清空防止后续持续异常风暴
                throw new KwDataFormatException(
                    $"帧总长 {totalLengthLong} 字节超过上限 {_maxFrameLength}（长度字段值 {payloadLength}），疑似协议错位或对端异常。");
            }

            int totalLength = (int)totalLengthLong;
            if (_buffer.Count < totalLength)
                break; // 半包：等下一块数据

            int start = _stripLengthField ? headerLength : 0;
            var frame = new byte[totalLength - start];
            _buffer.CopyTo(start, frame, 0, frame.Length);
            _buffer.RemoveRange(0, totalLength);
            await ctx.FireNextAsync(frame).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public override Task OnChannelInactiveAsync(IHandlerContext ctx)
    {
        _buffer.Clear();
        return Task.CompletedTask;
    }

    private long ReadLengthField()
    {
        int baseIndex = _lengthFieldOffset;
        switch (_lengthFieldSize)
        {
            case 1:
                return _buffer[baseIndex];
            case 2:
                return _byteOrder == FieldByteOrder.BigEndian
                    ? (long)((_buffer[baseIndex] << 8) | _buffer[baseIndex + 1])
                    : (long)(_buffer[baseIndex] | (_buffer[baseIndex + 1] << 8));
            default:
                return _byteOrder == FieldByteOrder.BigEndian
                    ? ((long)_buffer[baseIndex] << 24) | ((long)_buffer[baseIndex + 1] << 16)
                      | ((long)_buffer[baseIndex + 2] << 8) | _buffer[baseIndex + 3]
                    : (long)_buffer[baseIndex] | ((long)_buffer[baseIndex + 1] << 8)
                      | ((long)_buffer[baseIndex + 2] << 16) | ((long)_buffer[baseIndex + 3] << 24);
        }
    }
}
}
