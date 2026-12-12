using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using KaiWu.Toolkit.Printing;

namespace KaiWu.Toolkit.Pdf
{
/// <summary>
/// PDF 写入辅助（基于 PDFsharp 1.50，MIT 协议）：
/// 位图页/打印模板 → PDF（内容整页位图嵌入，中文渲染经 <see cref="PrintTemplateEngine"/> 由系统字体完成，无内嵌字体问题）；
/// 以及 PDF 合并、拆分等结构操作。
/// <para>需要可编辑文本的 PDF 请用模板渲染位图路径（文本以位图形式呈现，可打印可查阅不可选中）。</para>
/// </summary>
public static class PdfWriterHelper
{
    /// <summary>
    /// 位图页列表 → PDF 文件（每张位图一页，页面尺寸 = 位图物理尺寸，按位图 DPI 换算）。
    /// </summary>
    /// <param name="pages">位图页列表（由 <see cref="PrintTemplateEngine.RenderToBitmaps"/> 等产生；
    /// 方法内部不释放位图，由调用方管理生命周期）。不能为空序列——零页 PDF 无法落盘。</param>
    /// <param name="path">输出 PDF 路径。</param>
    /// <param name="title">文档标题（写入元数据，可空）。</param>
    /// <exception cref="ArgumentException"><paramref name="pages"/> 为空序列。</exception>
    public static void SaveFromBitmaps(IEnumerable<Bitmap> pages, string path, string? title = null)
    {
        if (pages is null) throw new ArgumentNullException(nameof(pages));
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("输出路径不能为空。", nameof(path));

        var pageList = pages as IList<Bitmap> ?? pages.ToList();
        if (pageList.Count == 0)
            throw new ArgumentException("位图页列表不能为空（零页 PDF 无法落盘）。", nameof(pages));

        using var document = new PdfDocument();
        if (!string.IsNullOrWhiteSpace(title))
            document.Info.Title = title;

        foreach (var bitmap in pageList)
        {
            var page = document.AddPage();
            // 像素 → 磅（pt）：pt = px * 72 / dpi；位图分辨率在渲染时已由 SetResolution 固定
            page.Width = bitmap.Width * 72d / bitmap.HorizontalResolution;
            page.Height = bitmap.Height * 72d / bitmap.VerticalResolution;

            using (var graphics = XGraphics.FromPdfPage(page))
            {
                // 经 PNG 流嵌入（PDFsharp 各版本通用、无损）。注意：PDFsharp 1.50（GDI 版）在 DrawImage 时即完成
                // 图像重编码读流，故 stream/image 的 using 必须包住 DrawImage（升级 PDFsharp 6 前请重新核实该生命周期）
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    stream.Position = 0;
                    using var image = XImage.FromStream(stream);
                    graphics.DrawImage(image, 0, 0, page.Width, page.Height);
                }
            }
        }

        EnsureDirectory(path);
        document.Save(path);
    }

    /// <summary>
    /// 打印模板 + 字段数据 → PDF 文件（同一渲染引擎，与打印/OFD 输出视觉一致）。
    /// </summary>
    /// <param name="template">打印模板。</param>
    /// <param name="dataSource">字段绑定数据（对象/字典均可），可空。</param>
    /// <param name="path">输出 PDF 路径。</param>
    /// <param name="title">文档标题（可空）。</param>
    /// <param name="dpi">渲染 DPI，默认 300。</param>
    public static void SaveFromTemplate(PrintTemplate template, object? dataSource,
        string path, string? title = null, float dpi = PrintTemplateEngine.DefaultDpi)
    {
        if (template is null) throw new ArgumentNullException(nameof(template));

        List<Bitmap> bitmaps = PrintTemplateEngine.RenderToBitmaps(template, dataSource, dpi);
        try
        {
            SaveFromBitmaps(bitmaps, path, title);
        }
        finally
        {
            foreach (var bitmap in bitmaps) bitmap.Dispose();
        }
    }

    /// <summary>合并多个 PDF 文件为一个（按传入顺序追加页）。</summary>
    /// <param name="sourcePaths">源 PDF 路径列表（顺序即合并顺序）。</param>
    /// <param name="outputPath">输出 PDF 路径。</param>
    public static void MergePdfFiles(IEnumerable<string> sourcePaths, string outputPath)
    {
        if (sourcePaths is null) throw new ArgumentNullException(nameof(sourcePaths));
        var sources = sourcePaths.ToList();
        if (sources.Count == 0)
            throw new ArgumentException("源 PDF 列表不能为空。", nameof(sourcePaths));

        using var target = new PdfDocument();
        foreach (string source in sources)
        {
            using var input = PdfReader.Open(source, PdfDocumentOpenMode.Import);
            for (var i = 0; i < input.PageCount; i++)
                target.AddPage(input.Pages[i]);
        }

        EnsureDirectory(outputPath);
        target.Save(outputPath);
    }

    /// <summary>把一个 PDF 按页拆分为多个单页 PDF，文件名形如 "{源名}_p{页码}.pdf"，返回生成文件路径列表。</summary>
    /// <param name="sourcePath">源 PDF 路径。</param>
    /// <param name="outputDirectory">输出目录（不存在自动创建）。</param>
    public static List<string> SplitPdfFile(string sourcePath, string outputDirectory)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("源 PDF 路径不能为空。", nameof(sourcePath));
        if (string.IsNullOrWhiteSpace(outputDirectory)) throw new ArgumentException("输出目录不能为空。", nameof(outputDirectory));
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("源 PDF 文件不存在。", sourcePath);

        Directory.CreateDirectory(outputDirectory);
        string baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var outputs = new List<string>();

        using var source = PdfReader.Open(sourcePath, PdfDocumentOpenMode.Import);
        for (var i = 0; i < source.PageCount; i++)
        {
            using var single = new PdfDocument();
            single.AddPage(source.Pages[i]);
            string outputPath = Path.Combine(outputDirectory, $"{baseName}_p{i + 1}.pdf");
            single.Save(outputPath);
            outputs.Add(outputPath);
        }
        return outputs;
    }

    private static void EnsureDirectory(string path)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
    }
}
}
