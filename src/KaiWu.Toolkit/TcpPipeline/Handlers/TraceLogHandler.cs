using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 诊断日志插件：把流经管线的入站/出站字节以十六进制形式写到 <see cref="Trace"/>
/// （发布版可用 DebugView 查看）。放在管线头部可观察原始收发，放在其他位置可观察该处的数据形态。
/// 纯观察者：始终原样转发，不影响数据流。
/// </summary>
public sealed class TraceLogHandler : ChannelHandlerAdapter
{
    private readonly string _label;
    private readonly int _maxBytesToLog;

    /// <summary>构造诊断日志插件。</summary>
    /// <param name="label">日志标签（区分多个连接，如设备名）。</param>
    /// <param name="maxBytesToLog">单条日志最多记录的字节数（超出部分省略），默认 64。</param>
    public TraceLogHandler(string label = "tcp", int maxBytesToLog = 64)
    {
        if (string.IsNullOrWhiteSpace(label))
            throw new ArgumentException("日志标签不能为空。", nameof(label));
        if (maxBytesToLog < 1)
            throw new ArgumentOutOfRangeException(nameof(maxBytesToLog), maxBytesToLog, "日志字节数上限必须大于 0。");
        _label = label;
        _maxBytesToLog = maxBytesToLog;
    }

    /// <inheritdoc/>
    public override async Task OnReadAsync(IHandlerContext ctx, object message)
    {
        Log("IN", message);
        await ctx.FireNextAsync(message).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override async Task OnWriteAsync(IHandlerContext ctx, object message)
    {
        Log("OUT", message);
        await ctx.FireWriteNextAsync(message).ConfigureAwait(false);
    }

    private void Log(string direction, object message)
    {
        if (!(message is byte[] bytes))
        {
            Trace.WriteLine($"[{_label}] {direction} {message.GetType().Name}", "KaiWu.TcpPipeline");
            return;
        }

        int visible = Math.Min(bytes.Length, _maxBytesToLog);
        var builder = new System.Text.StringBuilder(bytes.Length * 3 + 32);
        builder.Append(_label).Append(' ').Append(direction).Append(' ')
               .Append(bytes.Length).Append("B: ");
        for (var i = 0; i < visible; i++)
        {
            builder.Append(bytes[i].ToString("X2"));
            if (i < visible - 1) builder.Append(' ');
        }
        if (visible < bytes.Length)
            builder.Append(" ...");
        Trace.WriteLine(builder.ToString(), "KaiWu.TcpPipeline");
    }
}
}
