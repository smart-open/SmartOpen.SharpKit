using System;
using System.Threading.Tasks;
using KaiWu.Toolkit.Exceptions;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 长度字段编码器：出站 byte[] 净荷前插入长度字段（值 = 净荷字节数），与
/// <see cref="LengthFieldFrameDecoder"/> 配对使用（两侧参数须一致）。非 byte[] 消息原样透传。
/// 净荷长度超过长度字段可表示范围（1 字节字段 255 / 2 字节字段 65535）时抛
/// <see cref="KwDataFormatException"/>，绝不静默截断长度字段。
/// </summary>
public sealed class LengthFieldEncoder : ChannelHandlerAdapter
{
    private readonly int _lengthFieldSize;
    private readonly FieldByteOrder _byteOrder;
    private readonly long _maxPayloadLength;

    /// <summary>构造长度字段编码器。</summary>
    /// <param name="lengthFieldSize">长度字段宽度（1/2/4 字节），默认 2。</param>
    /// <param name="byteOrder">长度字段字节序，默认大端。</param>
    public LengthFieldEncoder(int lengthFieldSize = 2, FieldByteOrder byteOrder = FieldByteOrder.BigEndian)
    {
        if (lengthFieldSize != 1 && lengthFieldSize != 2 && lengthFieldSize != 4)
            throw new ArgumentOutOfRangeException(nameof(lengthFieldSize), lengthFieldSize, "长度字段宽度只支持 1/2/4 字节。");
        _lengthFieldSize = lengthFieldSize;
        _byteOrder = byteOrder;
        _maxPayloadLength = lengthFieldSize switch
        {
            1 => byte.MaxValue,
            2 => ushort.MaxValue,
            _ => int.MaxValue
        };
    }

    /// <inheritdoc/>
    public override async Task OnWriteAsync(IHandlerContext ctx, object message)
    {
        if (!(message is byte[] payload))
        {
            await ctx.FireWriteNextAsync(message).ConfigureAwait(false);
            return;
        }

        if (payload.Length > _maxPayloadLength)
            throw new KwDataFormatException(
                $"净荷长度 {payload.Length} 字节超过 {_lengthFieldSize} 字节长度字段的可表示上限 {_maxPayloadLength}，无法编码（请改用更宽的长度字段）。");

        var frame = new byte[_lengthFieldSize + payload.Length];
        WriteLengthField(frame, payload.Length);
        Buffer.BlockCopy(payload, 0, frame, _lengthFieldSize, payload.Length);
        await ctx.FireWriteNextAsync(frame).ConfigureAwait(false);
    }

    private void WriteLengthField(byte[] frame, int length)
    {
        unchecked
        {
            switch (_lengthFieldSize)
            {
                case 1:
                    frame[0] = (byte)length;
                    break;
                case 2:
                    if (_byteOrder == FieldByteOrder.BigEndian)
                    {
                        frame[0] = (byte)(length >> 8);
                        frame[1] = (byte)length;
                    }
                    else
                    {
                        frame[0] = (byte)length;
                        frame[1] = (byte)(length >> 8);
                    }
                    break;
                default:
                    if (_byteOrder == FieldByteOrder.BigEndian)
                    {
                        frame[0] = (byte)(length >> 24);
                        frame[1] = (byte)(length >> 16);
                        frame[2] = (byte)(length >> 8);
                        frame[3] = (byte)length;
                    }
                    else
                    {
                        frame[0] = (byte)length;
                        frame[1] = (byte)(length >> 8);
                        frame[2] = (byte)(length >> 16);
                        frame[3] = (byte)(length >> 24);
                    }
                    break;
            }
        }
    }
}
}
