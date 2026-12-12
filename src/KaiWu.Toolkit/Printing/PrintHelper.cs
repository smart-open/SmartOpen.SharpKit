using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Linq;
using System.Windows.Forms;

namespace KaiWu.Toolkit.Printing
{
/// <summary>
/// 打印辅助：打印机枚举、模板打印、位图打印（基于 <see cref="PrintDocument"/>，net48 自带
/// System.Drawing.Printing，仅 Windows）。
/// <para>打印版面语义：模板毫米坐标相对<b>纸张左上角</b> 1:1 映射，与 PDF/OFD 导出版面逐点一致。
/// 实现契约：PrintDocument 的 <see cref="System.Drawing.Printing.Margins"/> 固定为 0
/// （PrintDocument 默认边距为 1 英寸，不归零会使内容双重偏移且被缩放，故归零代码勿删）并保持
/// OriginAtMargins=true（此时 Graphics 原点=纸张左上角、e.MarginBounds=整页）；
/// <see cref="PrintTemplateWithDialog"/> 在用户确认对话框后、打印前再强制边距归零一次
/// （对话框/打印机驱动可能改写 DefaultPageSettings）。注意：打印机硬边距（典型 2~6mm）
/// 以内的内容会被物理裁切，模板内容距纸边 ≥ 打印机硬边距即可安全。</para>
/// <para>打印调用是同步阻塞的（PrintDocument.Print），不要在 UI 线程直接打印大文档（先渲染后台线程）；
/// <see cref="PrintTemplateWithDialog"/> 弹出打印对话框，须在 STA/UI 线程调用（MTA 后台线程会抛异常）。</para>
/// </summary>
public static class PrintHelper
{
    /// <summary>枚举本机已安装打印机名列表。Print Spooler 未启动等系统异常场景返回空列表（原因写 <see cref="System.Diagnostics.Trace"/>）。</summary>
    public static IReadOnlyList<string> GetInstalledPrinters()
    {
        try
        {
            return PrinterSettings.InstalledPrinters.Cast<string>().ToList();
        }
        catch
        {
            // 与 GetDefaultPrinter 同口径：Spooler 服务不可用等环境异常不向调用方抛
            System.Diagnostics.Trace.WriteLine("枚举打印机失败（Print Spooler 未启动等）。", "KaiWu.Printing");
            return new string[0];
        }
    }

    /// <summary>默认打印机名；未安装任何打印机返回 null。</summary>
    public static string? GetDefaultPrinter()
    {
        try
        {
            var settings = new PrinterSettings();
            return settings.IsValid ? settings.PrinterName : null;
        }
        catch
        {
            return null; // 无打印机环境（如未启动 Print Spooler 服务）
        }
    }

    /// <summary>
    /// 打印模板（模板 → 位图 → PrintDocument，与 PDF/OFD 导出同一渲染口径）。
    /// </summary>
    /// <param name="template">打印模板。</param>
    /// <param name="dataSource">字段绑定数据（对象/字典均可），可空。</param>
    /// <param name="printerName">目标打印机名；null 用默认打印机。</param>
    /// <param name="copies">份数，默认 1。</param>
    /// <param name="dpi">渲染 DPI，默认 300。</param>
    public static void PrintTemplate(PrintTemplate template, object? dataSource = null,
        string? printerName = null, int copies = 1, float dpi = PrintTemplateEngine.DefaultDpi)
    {
        if (template is null) throw new ArgumentNullException(nameof(template));
        List<Bitmap> bitmaps = PrintTemplateEngine.RenderToBitmaps(template, dataSource, dpi);
        try
        {
            PrintBitmaps(bitmaps, printerName, template.Name, copies);
        }
        finally
        {
            foreach (var bmp in bitmaps) bmp.Dispose();
        }
    }

    /// <summary>
    /// 打印位图页列表：每张位图一页，按整页区域等比缩放居中。
    /// <para>版面契约：Margins 固定为 0 + OriginAtMargins=true，图形原点=纸张左上角、
    /// e.MarginBounds=整页——位图按整页 1:1 缩放（同尺寸位图无缩放），与 PDF/OFD 导出版面一致；
    /// 打印机硬边距（典型 2~6mm）以内的内容会被物理裁切。PrintDocument 默认边距为 1 英寸，
    /// 不归零会使位图被缩到约 0.758 倍（A4）且整体偏移，故边距归零代码勿删。</para>
    /// </summary>
    /// <param name="bitmaps">位图页（调用后内部会逐张渲染打印，位图由调用方管理生命周期）。</param>
    /// <param name="printerName">目标打印机名；null 用默认打印机。</param>
    /// <param name="jobName">打印任务名。</param>
    /// <param name="copies">份数，默认 1。</param>
    /// <exception cref="InvalidOperationException">指定打印机不可用（名称无效/未连接/Spooler 未启动）。</exception>
    public static void PrintBitmaps(IEnumerable<Bitmap> bitmaps, string? printerName = null,
        string jobName = "KaiWu 打印", int copies = 1)
    {
        if (bitmaps is null) throw new ArgumentNullException(nameof(bitmaps));
        if (copies < 1) throw new ArgumentOutOfRangeException(nameof(copies), copies, "份数必须大于 0。");
        var pages = bitmaps.ToList();
        if (pages.Count == 0) return;

        using var document = new PrintDocument();
        document.DocumentName = jobName;
        if (!string.IsNullOrWhiteSpace(printerName))
            document.PrinterSettings.PrinterName = printerName;
        if (!document.PrinterSettings.IsValid)
            throw new InvalidOperationException(
                $"打印机不可用：{printerName ?? "(默认打印机)"}。请检查 Print Spooler 服务与打印机连接。");
        document.PrinterSettings.Copies = (short)Math.Min(copies, short.MaxValue);
        // 坐标系契约（2026-12-12 探针在真实 PrintPage 事件实测，Microsoft Print to PDF）：
        // e.MarginBounds 恒为页面系坐标、不随 OriginAtMargins 调整；而 OriginAtMargins=true 时
        // Graphics 原点平移到 (Margins.Left, Margins.Top)——若保持 PrintDocument 默认的 1 英寸边距，
        // DrawFit 以 MarginBounds 定位会双重偏移（A4 内容落在约 50.8mm 处）且位图被缩至约 0.758 倍。
        // 因此 Margins 必须归零：原点=纸张左上角、MarginBounds=整页，毫米定位与 PDF/OFD 导出一致（勿删）。
        document.OriginAtMargins = true;
        document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

        int pageIndex = 0;
        document.PrintPage += (sender, e) =>
        {
            Bitmap bitmap = pages[pageIndex];
            DrawFit(e.Graphics, bitmap, e.MarginBounds);
            pageIndex++;
            e.HasMorePages = pageIndex < pages.Count;
        };
        document.Print(); // 同步阻塞直到打印队列接收完毕
    }

    /// <summary>弹出系统打印对话框选择打印机与参数后打印（仅交互场景；返回 false 表示用户取消）。
    /// 版面契约同 <see cref="PrintBitmaps"/>：Margins 固定为 0 + OriginAtMargins=true，模板毫米坐标
    /// 相对纸张左上角 1:1 映射、与 PDF/OFD 导出版面一致（打印机硬边距内的内容会被物理裁切）。
    /// WinForms PrintDialog 无 AllowMargins 属性（对话框 UI 本身不含边距项），但对话框/打印机驱动
    /// 可能改写 DefaultPageSettings，故用户确认后、打印前再强制边距归零一次守住坐标系契约。</summary>
    public static bool PrintTemplateWithDialog(PrintTemplate template, object? dataSource = null, float dpi = PrintTemplateEngine.DefaultDpi)
    {
        if (template is null) throw new ArgumentNullException(nameof(template));

        List<Bitmap> bitmaps = PrintTemplateEngine.RenderToBitmaps(template, dataSource, dpi);
        try
        {
            using var document = new PrintDocument();
            document.DocumentName = template.Name;
            // 坐标系契约同 PrintBitmaps：Margins 归零 + OriginAtMargins=true（勿删，理由见 PrintBitmaps 注释）
            document.OriginAtMargins = true;
            document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            int pageIndex = 0;
            document.PrintPage += (sender, e) =>
            {
                DrawFit(e.Graphics, bitmaps[pageIndex], e.MarginBounds);
                pageIndex++;
                e.HasMorePages = pageIndex < bitmaps.Count;
            };

            // WinForms PrintDialog 无 AllowMargins 属性可设（该对话框 UI 不含边距项）；但对话框/
            // 打印机驱动可能改写 DefaultPageSettings.Margins，确认后打印前强制归零兜底守住坐标系契约
            using var dialog = new PrintDialog { Document = document, UseEXDialog = true };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                return false;
            document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            document.Print();
            return true;
        }
        finally
        {
            foreach (var bmp in bitmaps) bmp.Dispose();
        }
    }

    /// <summary>按整页区域（Margins=0 时 e.MarginBounds 即整页）等比缩放并居中绘制位图。</summary>
    private static void DrawFit(Graphics graphics, Bitmap bitmap, Rectangle marginBounds)
    {
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;

        double scaleX = marginBounds.Width / (double)bitmap.Width;
        double scaleY = marginBounds.Height / (double)bitmap.Height;
        double scale = Math.Min(scaleX, scaleY);
        int drawWidth = (int)(bitmap.Width * scale);
        int drawHeight = (int)(bitmap.Height * scale);
        int offsetX = marginBounds.Left + (marginBounds.Width - drawWidth) / 2;
        int offsetY = marginBounds.Top + (marginBounds.Height - drawHeight) / 2;

        graphics.DrawImage(bitmap, offsetX, offsetY, drawWidth, drawHeight);
    }
}
}
