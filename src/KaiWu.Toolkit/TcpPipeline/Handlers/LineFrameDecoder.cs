using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KaiWu.Toolkit.Exceptions;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 行分隔拆包解码器（粘包/半包处理，对标 Netty LineBasedFrameDecoder）：
/// 按换行符 \n 拆分（自动剥离行尾 \r），每行输出一个 byte[] 帧（不含换行符）。
/// 有内部累积缓冲，**一个客户端实例独享一个实例，不可共享/复用**。
/// </summary>
public sealed class LineFrameDecoder : ChannelHandlerAdapter
{
    private readonly List<byte> _buffer = new List<byte>();
    private readonly int _maxLineLength;

    /// <summary>构造行拆包解码器。</summary>
    /// <param name="maxLineLength">单行长度上限（字节）；缓冲超上限仍无换行符时抛
    /// <see cref="KwDataFormatException"/>（视为协议错位，交由异常处理链），默认 64KB。</param>
    public LineFrameDecoder(int maxLineLength = 64 * 1024)
    {
        if (maxLineLength < 1)
            throw new ArgumentOutOfRangeException(nameof(maxLineLength), maxLineLength, "行长度上限必须大于 0。");
        _maxLineLength = maxLineLength;
    }

    /// <inheritdoc/>
    public override async Task OnReadAsync(IHandlerContext ctx, object message)
    {
        if (!(message is byte[] chunk))
        {
            await ctx.FireNextAsync(message).ConfigureAwait(false); // 非字节块（已被上游解码）原样透传
            return;
        }

        _buffer.AddRange(chunk);

        int searchStart = 0;
        while (true)
        {
            int delimiterIndex = _buffer.IndexOf((byte)'\n', searchStart);
            if (delimiterIndex < 0)
                break;

            int lineLength = delimiterIndex - searchStart;
            if (lineLength > 0 && _buffer[delimiterIndex - 1] == (byte)'\r')
                lineLength--; // 兼容 Windows CRLF

            var frame = new byte[lineLength];
            _buffer.CopyTo(searchStart, frame, 0, lineLength);
            await ctx.FireNextAsync(frame).ConfigureAwait(false);
            searchStart = delimiterIndex + 1;
        }

        if (searchStart > 0)
            _buffer.RemoveRange(0, searchStart);

        if (_buffer.Count > _maxLineLength)
        {
            _buffer.Clear(); // 协议错位后缓冲区数据不可恢复，清空防止后续持续异常风暴
            throw new KwDataFormatException(
                $"已累积超过 {_maxLineLength} 字节仍未遇到换行符（行长度上限 {_maxLineLength}），疑似协议错位或对端异常。");
        }
    }

    /// <inheritdoc/>
    public override Task OnChannelInactiveAsync(IHandlerContext ctx)
    {
        _buffer.Clear(); // 断开后重置状态，实例可随客户端复用
        return Task.CompletedTask;
    }
}
}
