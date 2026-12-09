using System;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;

namespace KaiWu.Toolkit.EventBus
{
/// <summary>
/// 方案三（推荐）：System.Threading.Channels 队列。
/// 读写高效、API 极简；默认无界，也可选有界模式获得背压。
/// </summary>
public sealed class ChannelEventQueue : IEventQueue
{
    private readonly Channel<object> _channel;

    /// <summary>无界队列（默认，推荐）。</summary>
    public ChannelEventQueue()
        => _channel = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true }); // 单读者省去并发读检查

    /// <summary>有界队列：容量满时 TryEnqueue 返回 false 形成背压。</summary>
    public ChannelEventQueue(int boundedCapacity)
    {
        if (boundedCapacity < 1)
            throw new ArgumentOutOfRangeException(nameof(boundedCapacity), "容量必须大于 0。");

        _channel = Channel.CreateBounded<object>(new BoundedChannelOptions(boundedCapacity) { SingleReader = true });
    }

    /// <inheritdoc />
    public bool TryEnqueue(object item)
        => _channel.Writer.TryWrite(item);

    /// <inheritdoc />
    public async ValueTask<object?> DequeueAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _channel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    public void Dispose()
        => _channel.Writer.TryComplete();
}
}
