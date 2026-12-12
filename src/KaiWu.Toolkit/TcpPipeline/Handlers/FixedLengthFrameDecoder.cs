using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KaiWu.Toolkit.Exceptions;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 定长拆包解码器（粘包/半包处理，对标 Netty FixedLengthFrameDecoder）：
/// 按固定帧长拆分，凑满一帧输出一个 byte[]。有内部累积缓冲，**一个客户端实例独享一个实例，不可共享/复用**。
/// </summary>
public sealed class FixedLengthFrameDecoder : ChannelHandlerAdapter
{
    private readonly List<byte> _buffer = new List<byte>();
    private readonly int _frameLength;

    /// <summary>构造定长拆包解码器。</summary>
    /// <param name="frameLength">帧长（字节，必须大于 0）。</param>
    /// <remarks>内部累积缓冲天然受帧长上界约束：消费循环退出时残余必然不足一帧（&lt; frameLength），
    /// 不存在无限增长路径，故无需单独的缓冲上限参数（与 Line/LengthField 解码器的可配置上限不同）。</remarks>
    public FixedLengthFrameDecoder(int frameLength)
    {
        if (frameLength < 1)
            throw new ArgumentOutOfRangeException(nameof(frameLength), frameLength, "帧长必须大于 0。");
        _frameLength = frameLength;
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
        while (_buffer.Count >= _frameLength)
        {
            var frame = new byte[_frameLength];
            _buffer.CopyTo(0, frame, 0, _frameLength);
            _buffer.RemoveRange(0, _frameLength);
            await ctx.FireNextAsync(frame).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public override Task OnChannelInactiveAsync(IHandlerContext ctx)
    {
        _buffer.Clear();
        return Task.CompletedTask;
    }
}
}
