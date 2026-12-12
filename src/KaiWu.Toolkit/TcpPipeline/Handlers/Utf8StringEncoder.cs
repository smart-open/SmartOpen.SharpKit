using System;
using System.Text;
using System.Threading.Tasks;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>文本编码器：string → byte[]（默认 UTF-8，编码可配）。放在出站方向靠近传输层的位置。</summary>
public sealed class Utf8StringEncoder : ChannelHandlerAdapter
{
    private readonly Encoding _encoding;

    /// <summary>构造文本编码器。</summary>
    /// <param name="encoding">文本编码，默认 <see cref="Encoding.UTF8"/>。</param>
    public Utf8StringEncoder(Encoding? encoding = null)
    {
        _encoding = encoding ?? Encoding.UTF8;
    }

    /// <inheritdoc/>
    public override async Task OnWriteAsync(IHandlerContext ctx, object message)
    {
        if (message is string text)
            await ctx.FireWriteNextAsync(_encoding.GetBytes(text)).ConfigureAwait(false);
        else
            await ctx.FireWriteNextAsync(message).ConfigureAwait(false); // 非字符串原样透传
    }
}
}
