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
    /// 打印位图页列表：每张位图一页，按纸张可用区域等比缩放居中。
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
        // 图形原点对齐边距框（MarginBounds 为页面系坐标）：默认 OriginAtMargins=false 时原点在打印机
        // 可打印区左上角，两者叠加会让内容整体偏移打印机硬边距（典型 2~6mm），破坏毫米定位承诺
        document.OriginAtMargins = true;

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

    /// <summary>弹出系统打印对话框选择打印机与参数后打印（仅交互场景；返回 false 表示用户取消）。</summary>
    public static bool PrintTemplateWithDialog(PrintTemplate template, object? dataSource = null, float dpi = PrintTemplateEngine.DefaultDpi)
    {
        if (template is null) throw new ArgumentNullException(nameof(template));

        List<Bitmap> bitmaps = PrintTemplateEngine.RenderToBitmaps(template, dataSource, dpi);
        try
        {
            using var document = new PrintDocument();
            document.DocumentName = template.Name;
            // 同 PrintBitmaps：图形原点对齐边距框，消除打印机硬边距叠加偏移
            document.OriginAtMargins = true;
            int pageIndex = 0;
            document.PrintPage += (sender, e) =>
            {
                DrawFit(e.Graphics, bitmaps[pageIndex], e.MarginBounds);
                pageIndex++;
                e.HasMorePages = pageIndex < bitmaps.Count;
            };

            using var dialog = new PrintDialog { Document = document, UseEXDialog = true };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                return false;
            document.Print();
            return true;
        }
        finally
        {
            foreach (var bmp in bitmaps) bmp.Dispose();
        }
    }

    /// <summary>按纸张可用区域等比缩放并居中绘制位图。</summary>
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
