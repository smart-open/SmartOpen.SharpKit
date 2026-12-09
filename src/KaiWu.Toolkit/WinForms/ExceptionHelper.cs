#if WINDOWS
using System;
using System.Windows.Forms;

namespace KaiWu.Toolkit.WinForms
{
/// <summary>
/// 通用 try-catch 弹窗帮助类：捕获异常后在 UI 线程弹出错误提示（自动处理跨线程）。
/// </summary>
public static class ExceptionHelper
{
    private static int _showing; // 弹窗重入防护标志（MessageBox 模态循环会泵消息，期间 Timer/消息处理仍可再次触发异常）

    /// <summary>
    /// 执行操作并捕获异常；发生异常时弹出错误消息框（包含异常类型名）。
    /// 已有错误弹窗处于模态循环时，后续异常折叠为 Trace 记录，防止窗口风暴。
    /// </summary>
    public static void ExceptionShow(Control? control, Action? action, string title = "错误")
    {
        try
        {
            action?.Invoke();
        }
        catch (Exception e)
        {
            string message = $"{e.GetType().Name}: {e.Message}";
            // 已在 UI 线程时 TryInvoke 直接执行并返回 true；跨线程时自动 Invoke。
            // 控件失效（未创建句柄/已释放）时降级为 Trace——后台线程弹无属主窗体会脱离 UI 线程归属
            if (control is null)
                ShowError(message, title);
            else if (!control.TryInvoke(() => ShowError(message, title)))
                System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit 错误弹窗（控件失效降级）: {message}");
        }
    }

    /// <summary>
    /// 无控件上下文版本：执行操作并捕获异常，发生异常时弹出错误消息框。
    /// </summary>
    public static void ExceptionShow(Action? action, string title = "错误")
        => ExceptionShow(null, action, title);

    private static void ShowError(string message, string title)
    {
        if (System.Threading.Interlocked.Exchange(ref _showing, 1) != 0)
        {
            System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit 错误弹窗（抑制重复）: {message}");
            return;
        }

        try
        {
            MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _showing, 0);
        }
    }
}
}
#endif
