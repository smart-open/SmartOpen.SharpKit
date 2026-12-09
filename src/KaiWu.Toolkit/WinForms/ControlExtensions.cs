#if WINDOWS
using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace KaiWu.Toolkit.WinForms
{
/// <summary>
/// WinForms 控件跨线程安全访问扩展（跨线程 UI 操作全库唯一入口）。
/// 控件为 null 或已释放时静默跳过；执行异常通过 <paramref name="onError"/> 回调上报
/// （缺省写 <see cref="System.Diagnostics.Trace"/>，发布版可见）。
/// </summary>
public static class ControlExtensions
{
    /// <summary>同步在 UI 线程执行操作（阻塞当前线程直到完成）；当前已在 UI 线程则直接执行。</summary>
    /// <remarks>
    /// 注意：<see cref="Control.InvokeRequired"/> 在句柄未创建时恒返回 false（.NET Framework 已知行为）。
    /// 为避免后台线程在该窗口期误判"已在 UI 线程"而直接跨线程操作控件，句柄未创建时本方法**跳过执行**
    /// 并写 Trace。窗体构造期间（Show 之前）的 UI 初始化请直接在 UI 线程操作属性，勿经本方法。
    /// </remarks>
    public static void InvokeIfRequired(this Control control, Action action, Action<Exception>? onError = null)
    {
        if (control is null || control.IsDisposed || action is null)
            return;
        if (!control.IsHandleCreated)
        {
            SkipNoHandle(control);
            return;
        }

        try
        {
            if (control.InvokeRequired)
                control.Invoke(action);
            else
                action();
        }
        catch (Exception ex)
        {
            ReportError(onError, ex);
        }
    }

    /// <summary>异步在 UI 线程执行操作（BeginInvoke，不阻塞后台线程，规避死锁）。</summary>
    public static void BeginInvokeIfRequired(this Control control, Action action, Action<Exception>? onError = null)
    {
        if (control is null || control.IsDisposed || action is null)
            return;
        if (!control.IsHandleCreated)
        {
            SkipNoHandle(control);
            return;
        }

        if (control.InvokeRequired)
        {
            try
            {
                // IsDisposed 检查与 BeginInvoke 之间存在释放竞态（句柄可能刚好销毁），BeginInvoke 自身抛出也须上报
                control.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        ReportError(onError, ex);
                    }
                }));
            }
            catch (Exception ex)
            {
                ReportError(onError, ex);
            }
        }
        else
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ReportError(onError, ex);
            }
        }
    }

    /// <summary>同步在 UI 线程执行操作并返回是否成功；需要知晓成败时使用，语义同 <see cref="InvokeIfRequired"/>。</summary>
    public static bool TryInvoke(this Control control, Action action, Action<Exception>? onError = null)
    {
        if (control is null || control.IsDisposed || action is null)
            return false;
        if (!control.IsHandleCreated)
        {
            SkipNoHandle(control);
            return false;
        }

        try
        {
            if (control.InvokeRequired)
                control.Invoke(action);
            else
                action();
            return true;
        }
        catch (Exception ex)
        {
            ReportError(onError, ex);
            return false;
        }
    }

    /// <summary>句柄未创建：无法可靠判断线程归属（InvokeRequired 恒 false），跳过执行防跨线程访问，写 Trace 提示。</summary>
    private static void SkipNoHandle(Control control)
        => System.Diagnostics.Trace.WriteLine(
            $"KaiWu.Toolkit: 控件 {control.GetType().Name} 句柄尚未创建，跨线程 UI 更新已跳过（窗体 Show 前请勿经扩展方法更新 UI）。");

    /// <summary>跨线程安全设置文本。</summary>
    public static void SetTextSafe(this Control control, string? text)
        => control.InvokeIfRequired(() => control.Text = text ?? string.Empty);

    /// <summary>
    /// SafeInvoke：跨线程安全更新 UI（<see cref="BeginInvokeIfRequired"/> 的别名，
    /// 异步执行不阻塞后台线程，规避 Invoke 死锁）。
    /// </summary>
    public static void SafeInvoke(this Control control, Action action, Action<Exception>? onError = null)
        => control.BeginInvokeIfRequired(action, onError);

    private static void ReportError(Action<Exception>? onError, Exception ex)
    {
        if (onError != null)
        {
            try
            {
                onError(ex);
            }
            catch (Exception cbEx)
            {
                // 回调自身异常不得击穿主流程（尤其 BeginInvoke 路径：会被派发进 UI 线程消息泵）
                System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit onError 回调异常: {cbEx}");
            }
        }
        else
            System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit UI 更新异常: {ex}"); // 发布版可见，替代控制台
    }
}
#endif
}
