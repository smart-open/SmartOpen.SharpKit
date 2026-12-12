using System;
using System.Text;
using System.Threading.Tasks;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 文本解码器：byte[] 帧 → 字符串（默认 UTF-8，编码可配）。
/// 必须放在拆包解码器**之后**（先成帧再解码）——直接对接原始接收块会把跨块的 UTF-8 多字节序列解坏。
/// </summary>
public sealed class Utf8StringDecoder : ChannelHandlerAdapter
{
    private readonly Encoding _encoding;

    /// <summary>构造文本解码器。</summary>
    /// <param name="encoding">文本编码，默认 <see cref="Encoding.UTF8"/>；设备常用 GBK 可传
    /// <c>Encoding.GetEncoding("GB18030")</c>。</param>
    public Utf8StringDecoder(Encoding? encoding = null)
    {
        _encoding = encoding ?? Encoding.UTF8;
    }

    /// <inheritdoc/>
    public override async Task OnReadAsync(IHandlerContext ctx, object message)
    {
        if (message is byte[] bytes)
            await ctx.FireNextAsync(_encoding.GetString(bytes)).ConfigureAwait(false);
        else
            await ctx.FireNextAsync(message).ConfigureAwait(false); // 非字节帧原样透传
    }
}
}
