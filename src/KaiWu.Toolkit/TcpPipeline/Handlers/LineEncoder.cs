using System;
using System.Text;
using System.Threading.Tasks;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 行编码器：出站消息自动追加换行符 \n（配合对端 <see cref="LineFrameDecoder"/>）。
/// 支持 string 与 byte[] 两种入参（byte[] 不做文本转换，仅追加换行）；其余类型原样透传。
/// </summary>
public sealed class LineEncoder : ChannelHandlerAdapter
{
    private readonly Encoding _encoding;

    /// <summary>构造行编码器。</summary>
    /// <param name="encoding">文本编码（仅 string 入参时使用），默认 <see cref="Encoding.UTF8"/>。</param>
    public LineEncoder(Encoding? encoding = null)
    {
        _encoding = encoding ?? Encoding.UTF8;
    }

    /// <inheritdoc/>
    public override async Task OnWriteAsync(IHandlerContext ctx, object message)
    {
        byte[] payload;
        switch (message)
        {
            case string text:
                payload = _encoding.GetBytes(text);
                break;
            case byte[] bytes:
                payload = bytes;
                break;
            default:
                await ctx.FireWriteNextAsync(message).ConfigureAwait(false); // 其余类型原样透传
                return;
        }

        var frame = new byte[payload.Length + 1];
        Buffer.BlockCopy(payload, 0, frame, 0, payload.Length);
        frame[frame.Length - 1] = (byte)'\n';
        await ctx.FireWriteNextAsync(frame).ConfigureAwait(false);
    }
}
}
