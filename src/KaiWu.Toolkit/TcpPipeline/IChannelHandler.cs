using System;
using System.Threading.Tasks;

namespace KaiWu.Toolkit.TcpPipeline
{
/// <summary>
/// 管线处理器上下文（类似 Netty 的 ChannelHandlerContext）：把消息沿管线继续传递。
/// </summary>
public interface IHandlerContext
{
    /// <summary>本处理器在管线中的注册名。</summary>
    string HandlerName { get; }

    /// <summary>
    /// 入站方向：把（解码后的）消息传给下一个（尾方向）处理器。
    /// 不调用即视为本处理器消费了该消息（截断）。请始终 await，保证消息顺序。
    /// </summary>
    Task FireNextAsync(object message);

    /// <summary>
    /// 出站方向：把消息传给上一个（头方向）处理器。
    /// 不调用即视为截断；最终到达传输层时消息必须为 byte[]（否则发送抛 <see cref="InvalidOperationException"/>）。
    /// 请始终 await。
    /// </summary>
    Task FireWriteNextAsync(object message);
}

/// <summary>
/// 管线处理器（类似 Netty 的 ChannelHandler）：入站消息按 AddFirst→AddLast 顺序流动（头→尾），
/// 出站消息按相反顺序（尾→头）流动；任一处理器不转发即视为消费（截断）。
/// <para>
/// 线程约定：同一连接的 <see cref="OnReadAsync"/> 由单一接收循环**顺序**调用（无并发）；
/// <see cref="OnWriteAsync"/> 可能被并发调用（多线程同时发送），有状态处理器须自行保证线程安全。
/// 解码/编码类插件有内部缓冲，**一个客户端实例必须独享一套处理器实例，不可跨客户端共享**。</para>
/// </summary>
public interface IChannelHandler
{
    /// <summary>连接建立后调用（对管线内所有处理器头→尾各调用一次）。</summary>
    Task OnChannelActiveAsync(IHandlerContext ctx);

    /// <summary>连接断开后调用（对管线内所有处理器头→尾各调用一次；主动关闭与对端断开都会触发，仅一次）。</summary>
    Task OnChannelInactiveAsync(IHandlerContext ctx);

    /// <summary>
    /// 收到入站消息：管线首处理器收到的是 byte[] 原始接收块（可能粘包/半包）。
    /// 解码出完整帧后经 <see cref="IHandlerContext.FireNextAsync"/> 逐帧转发。
    /// </summary>
    Task OnReadAsync(IHandlerContext ctx, object message);

    /// <summary>出站消息经过（尾→头传播；最终到达传输层的消息必须为 byte[]）。</summary>
    Task OnWriteAsync(IHandlerContext ctx, object message);

    /// <summary>
    /// 处理器链上发生异常时调用（从出错处理器的下一个起向尾方向传播）；
    /// 正常返回即视为已处理（传播终止），抛出异常则继续向尾方向传播；
    /// 无人处理时触发管线 <see cref="ChannelPipeline.UnhandledException"/> 事件。
    /// </summary>
    Task OnExceptionAsync(IHandlerContext ctx, Exception exception);
}

/// <summary>
/// 处理器适配基类：入站/出站默认原样转发（透传），连接事件默认忽略，异常默认继续向尾方向传播。
/// 按需重写感兴趣的方法（转发类方法重写后请记得调用 <c>ctx.FireNextAsync</c>/<c>FireWriteNextAsync</c>）。
/// </summary>
public abstract class ChannelHandlerAdapter : IChannelHandler
{
    /// <inheritdoc/>
    public virtual Task OnChannelActiveAsync(IHandlerContext ctx) => Task.CompletedTask;

    /// <inheritdoc/>
    public virtual Task OnChannelInactiveAsync(IHandlerContext ctx) => Task.CompletedTask;

    /// <inheritdoc/>
    public virtual Task OnReadAsync(IHandlerContext ctx, object message) => ctx.FireNextAsync(message);

    /// <inheritdoc/>
    public virtual Task OnWriteAsync(IHandlerContext ctx, object message) => ctx.FireWriteNextAsync(message);

    /// <inheritdoc/>
    public virtual Task OnExceptionAsync(IHandlerContext ctx, Exception exception) => Task.FromException(exception);
}
}
