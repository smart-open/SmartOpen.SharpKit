#if WINDOWS
using System;
using System.IO;
using Xunit;
using KaiWu.Toolkit.WinForms;

namespace KaiWu.Toolkit.Tests
{
/// <summary>
/// WinForms 扩展回归测试：只覆盖不依赖真实窗口句柄的操作
/// （DataGridView 在测试线程构造不创建句柄，ExportToCsv/跨线程守卫可安全调用；
/// 弹窗类 ExceptionHelper 会阻塞测试进程，不在自动化范围，经示例工程人工验证）。
/// </summary>
public class WinFormsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kwt-winforms-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void CrossThreadGuards_SkipWhenHandleNotCreated()
    {
        using var grid = new System.Windows.Forms.DataGridView(); // 未创建句柄：InvokeRequired 恒 false 的陷阱窗口

        var executed = false;
        // TryInvoke 返回 false 且不抛异常（InvokeIfRequired/BeginInvokeIfRequired 同语义跳过）
        Assert.False(grid.TryInvoke(() => executed = true));
        Assert.False(executed);

        grid.InvokeIfRequired(() => executed = true); // 静默跳过 + Trace，不抛
        grid.BeginInvokeIfRequired(() => executed = true);
        Assert.False(executed);
    }

    [Fact]
    public void CrossThreadGuards_NullAndDisposedControl_AreNoOps()
    {
        System.Windows.Forms.DataGridView? nullGrid = null;
        nullGrid!.TryInvoke(() => { }); // null 控件：静默（扩展方法的 null 容忍契约）

        var grid = new System.Windows.Forms.DataGridView();
        grid.Dispose();
        Assert.False(grid.TryInvoke(() => { })); // 已释放：静默
    }

    [Fact]
    public void ExportToCsv_WritesUtf8BomAndContent_WithoutHandle()
    {
        using var grid = new System.Windows.Forms.DataGridView();
        grid.Columns.Add("colIp", "IP");
        grid.Columns.Add("colPort", "端口");
        grid.Rows.Add("192.168.0.1", 502);
        grid.Rows.Add("10.0.0.2", 4840);

        var path = Path.Combine(_dir, "export.csv");
        Assert.True(grid.ExportToCsv(path, onlyVisibleColumns: false));

        var text = File.ReadAllText(path);
        Assert.Contains("IP,端口", text);
        Assert.Contains("192.168.0.1,502", text);
        Assert.Contains("10.0.0.2,4840", text);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(0xEF, bytes[0]); // UTF-8 BOM（Excel 兼容）
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
    }

    [Fact]
    public void ExportToCsv_BlankPath_Throws()
    {
        using var grid = new System.Windows.Forms.DataGridView();
        Assert.Throws<ArgumentException>(() => grid.ExportToCsv(" "));
    }

    [Fact]
    public void ExportToCsv_InvalidPath_ReturnsFalse()
    {
        using var grid = new System.Windows.Forms.DataGridView();
        grid.Columns.Add("c", "c");
        // 自动建目录后"父目录不存在"已不是失败场景；用 Windows 非法路径字符触发失败
        // （Path.Combine 会提前校验非法字符，故手工拼接绕过构造期校验）
        Assert.False(grid.ExportToCsv(_dir + "\\illegal|name.csv"));
        Assert.Throws<ArgumentException>(() => grid.ExportToCsv(null!)); // 空引用按"路径为空"参数错误抛
    }
}
}
#endif
