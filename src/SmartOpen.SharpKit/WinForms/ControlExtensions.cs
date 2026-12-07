#if WINDOWS
using System.Windows.Forms;

namespace SmartOpen.SharpKit.WinForms;

/// <summary>WinForms 控件的跨线程安全访问扩展；控件已释放时静默跳过。</summary>
public static class ControlExtensions
{
    /// <summary>在 UI 线程执行操作；当前已在 UI 线程则直接执行。</summary>
    public static void InvokeIfRequired(this Control control, Action action)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(action);
        if (control.IsDisposed)
            return;

        if (control.InvokeRequired)
            control.Invoke(action);
        else
            action();
    }

    /// <summary>异步在 UI 线程执行操作。</summary>
    public static void BeginInvokeIfRequired(this Control control, Action action)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(action);
        if (control.IsDisposed)
            return;

        if (control.InvokeRequired)
            control.BeginInvoke(action);
        else
            action();
    }

    /// <summary>跨线程安全设置文本。</summary>
    public static void SetTextSafe(this Control control, string? text)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.InvokeIfRequired(() => control.Text = text ?? string.Empty);
    }
}
#endif
