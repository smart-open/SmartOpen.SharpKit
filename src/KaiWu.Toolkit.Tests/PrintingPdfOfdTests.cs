using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Xunit;
using KaiWu.Toolkit.Printing;
using KaiWu.Toolkit.Pdf;
using KaiWu.Toolkit.Ofd;

namespace KaiWu.Toolkit.Tests
{
public class PrintingPdfOfdTests : IDisposable
{
    private readonly string _tempDirectory;

    public PrintingPdfOfdTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"KaiWuPrintTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDirectory, recursive: true); } catch { /* 临时目录清理失败忽略 */ }
    }

    private string TempPath(string fileName) => Path.Combine(_tempDirectory, fileName);

    #region PrintTemplateEngine / 模板

    [Theory]
    [InlineData("订单号：{{OrderNo}}", "订单号：A20261211")]
    [InlineData("{{Name1}}{{Name2}}", "开物Toolkit")] // 紧邻占位符
    [InlineData("无占位符文本", "无占位符文本")]
    [InlineData("缺失：{{Missing}}！", "缺失：！")]   // 缺失字段替换为空串
    public void PrintTemplateEngine_ResolvePlaceholders_ReplacesBoundFields(string content, string expected)
    {
        var data = new Dictionary<string, string?> { ["OrderNo"] = "A20261211", ["name1"] = "开物", ["name2"] = "Toolkit" };
        Assert.Equal(expected, PrintTemplateEngine.ResolvePlaceholders(content, data));
    }

    [Fact]
    public void PrintTemplateEngine_NullData_ClearsAllPlaceholders()
    {
        Assert.Equal("：", PrintTemplateEngine.ResolvePlaceholders("{{A}}：{{B}}", null));
    }

    [Fact]
    public void PrintTemplateEngine_RenderToBitmaps_CorrectSizeAndCount()
    {
        var template = new PrintTemplate()
            .Add(new TextElement { X = 10, Y = 10, Width = 100, Height = 10, Content = "{{Title}}：{{Value}}" })
            .Add(new LineElement { X = 10, Y = 25, Width = 180, Height = 0 })
            .Add(new RectangleElement { X = 10, Y = 30, Width = 80, Height = 20, FillColor = "#EEEEEE" });

        List<Bitmap> bitmaps = PrintTemplateEngine.RenderToBitmaps(template,
            new { Title = "称重记录", Value = "12.5 kg" }, dpi: 96);

        Assert.Single(bitmaps);
        Assert.InRange(bitmaps[0].Width * 25.4 / bitmaps[0].HorizontalResolution, 209.5, 210.5); // A4 宽 ≈ 210mm
        Assert.InRange(bitmaps[0].Height * 25.4 / bitmaps[0].VerticalResolution, 296.5, 297.5);  // A4 高 ≈ 297mm
        foreach (var bmp in bitmaps) bmp.Dispose();
    }

    [Fact]
    public void PrintTemplate_JsonRoundTrip_PreservesElements()
    {
        var template = new PrintTemplate { Name = "标签模板", PageWidthMm = 100, PageHeightMm = 60 }
            .Add(new TextElement { Name = "标题", X = 5, Y = 5, Width = 90, Height = 8, Content = "{{Title}}", Bold = true })
            .Add(new LineElement { X = 5, Y = 15, Width = 90, Height = 0 })
            .Add(new RectangleElement { X = 5, Y = 20, Width = 40, Height = 15, FillColor = "#F0F0F0" })
            .Add(new ImageElement { X = 55, Y = 20, Width = 30, Height = 30, ImageData = CreateTinyImageBase64() });

        string json = template.ToJson();
        PrintTemplate? restored = PrintTemplate.FromJson(json);

        Assert.NotNull(restored);
        Assert.Equal("标签模板", restored!.Name);
        Assert.Equal(4, restored.Elements.Count);
        var text = Assert.IsType<TextElement>(restored.Elements[0]);
        Assert.Equal("{{Title}}", text.Content);
        Assert.True(text.Bold);
        Assert.IsType<LineElement>(restored.Elements[1]);
        Assert.Equal("#F0F0F0", Assert.IsType<RectangleElement>(restored.Elements[2]).FillColor);
        Assert.NotEmpty(Assert.IsType<ImageElement>(restored.Elements[3]).ImageData);
    }

    [Fact]
    public void PrintTemplate_LoadMissingFile_ReturnsNull()
    {
        Assert.Null(PrintTemplate.Load(TempPath("不存在.json")));
        Assert.Null(PrintTemplate.FromJson("{ 不是 JSON"));
    }

    /// <summary>打印机不可用时 PrintBitmaps 抛 InvalidOperationException（不依赖真实打印机的确定性断言）。</summary>
    [Fact]
    public void PrintBitmaps_InvalidPrinterName_ThrowsInvalidOperation()
    {
        using var bitmap = new Bitmap(50, 30);
        var ex = Assert.Throws<InvalidOperationException>(() =>
            PrintHelper.PrintBitmaps(new[] { bitmap }, printerName: "KaiWu 不存在的打印机 __None"));
        Assert.Contains("打印机不可用", ex.Message);
    }

    /// <summary>
    /// 真实打印机环境冒烟（无打印机/虚拟打印机环境自动跳过——虚拟机会弹"另存为"对话框挂起自动化测试）。
    /// 注意：本用例是环境冒烟而非行为断言；有真实打印机时仅验证枚举与调用路径不崩，异常路径的行为断言
    /// 由 <see cref="PrintBitmaps_InvalidPrinterName_ThrowsInvalidOperation"/> 覆盖。
    /// </summary>
    [Fact]
    public void PrintHelper_PrintBitmaps_NoPrinterEnvironment_DoesNothing()
    {
        // 无打印机环境（CI/精简系统）跳过真实打印，方法不应抛异常路径崩溃
        string? defaultPrinter = PrintHelper.GetDefaultPrinter();
        if (defaultPrinter is null) return;

        Assert.NotEmpty(PrintHelper.GetInstalledPrinters());

        // 虚拟打印机会弹"另存为"对话框挂起自动化测试，跳过真实打印（仅验证枚举与调用路径不崩）
        if (defaultPrinter.Equals("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase)
            || defaultPrinter.Equals("Microsoft XPS Document Writer", StringComparison.OrdinalIgnoreCase))
            return;

        using var bitmap = new Bitmap(200, 100);
        PrintHelper.PrintBitmaps(new[] { bitmap }, jobName: "KaiWu 测试");
    }

    [Fact]
    public void OfdWriter_EmptyImageBetweenValidImages_ResourceIdsStayAligned()
    {
        // 历史 bug：WritePublicRes 把空图片也登记进 MultiMedia，而 WritePages 只给非空图片编号——
        // 中间夹一个空图片对象会导致 ResourceID 与资源表错位（产出损坏/错图 OFD）
        var document = new OfdDocument { Title = "错位回归", PageWidthMm = 210, PageHeightMm = 297 };
        document.AddPage()
            .Add(new OfdImageObject { X = 10, Y = 10, Width = 20, Height = 20, ImageData = Array.Empty<byte>() }) // 空图片
            .Add(new OfdImageObject { X = 40, Y = 10, Width = 20, Height = 20, ImageData = CreateTinyImageBytes() }); // 唯一有效图片

        string path = TempPath("空图片错位回归.ofd");
        OfdWriter.Save(document, path);

        OfdDocument restored = OfdReader.Load(path);
        OfdImageObject image = Assert.IsType<OfdImageObject>(restored.Pages[0].Elements
            .Single(element => element is OfdImageObject img && img.ImageData.Length > 0));
        // 唯一有效图片经写入器 JPEG 转码后 ResourceID 必须指向真实图片字节
        //（历史 bug 下会指向空资源条目 → ImageData 为空；且写入器转码后不再是原 PNG 字节）
        Assert.Equal(0xFF, image.ImageData[0]); // JPEG 头 FF D8
        Assert.Equal(0xD8, image.ImageData[1]);
    }

    #endregion

    #region Pdf

    [Fact]
    public void PdfWriter_SaveFromTemplate_CreatesReadablePdf()
    {
        var template = new PrintTemplate()
            .Add(new TextElement { X = 20, Y = 20, Width = 150, Height = 10, Content = "{{OrderNo}} 出货单", FontSizePt = 16 })
            .Add(new LineElement { X = 20, Y = 35, Width = 170, Height = 0 });

        string path = TempPath("出货单.pdf");
        PdfWriterHelper.SaveFromTemplate(template, new { OrderNo = "A20261211" }, path, title: "出货单");

        Assert.True(File.Exists(path));
        PdfFileInfo info = PdfReaderHelper.GetInfo(path);
        Assert.Equal(1, info.PageCount);
        Assert.StartsWith("1.", info.Version);
        Assert.Equal("出货单", info.Title);
    }

    [Fact]
    public void PdfWriter_MergeAndSplit_PreservePageCounts()
    {
        var template = new PrintTemplate().Add(new RectangleElement { X = 10, Y = 10, Width = 50, Height = 50 });
        string pdf1 = TempPath("a.pdf");
        string pdf2 = TempPath("b.pdf");
        PdfWriterHelper.SaveFromTemplate(template, null, pdf1);
        PdfWriterHelper.SaveFromTemplate(template, null, pdf2);

        string merged = TempPath("merged.pdf");
        PdfWriterHelper.MergePdfFiles(new[] { pdf1, pdf2 }, merged);
        Assert.Equal(2, PdfReaderHelper.GetInfo(merged).PageCount);

        List<string> splitFiles = PdfWriterHelper.SplitPdfFile(merged, _tempDirectory);
        Assert.Equal(2, splitFiles.Count);
        foreach (string file in splitFiles)
            Assert.Equal(1, PdfReaderHelper.GetInfo(file).PageCount);
    }

    [Fact]
    public void PdfReader_ExtractText_FromNativePdf()
    {
        // 用 iTextSharp 生成一个原生文本 PDF（非位图页）验证读取侧文本提取
        string path = TempPath("native.pdf");
        using (var stream = new FileStream(path, FileMode.Create))
        {
            var document = new iTextSharp.text.Document();
            var writer = iTextSharp.text.pdf.PdfWriter.GetInstance(document, stream);
            document.Open();
            document.Add(new iTextSharp.text.Paragraph("Hello KaiWu Toolkit 12345"));
            document.Close();
            writer.Close();
        }

        Assert.Contains("Hello KaiWu Toolkit", PdfReaderHelper.ExtractPageText(path, 1));
        Assert.Contains("12345", PdfReaderHelper.ExtractAllText(path));
        Assert.True(PdfReaderHelper.TryExtractAllText(path, out string text));
        Assert.Contains("KaiWu", text);
    }

    [Fact]
    public void PdfReader_TryExtractInvalidFile_ReturnsFalse()
    {
        string badPath = TempPath("bad.pdf");
        File.WriteAllText(badPath, "这不是 PDF");
        Assert.False(PdfReaderHelper.TryExtractAllText(badPath, out string text));
        Assert.Equal(string.Empty, text);
        Assert.Throws<FileNotFoundException>(() => PdfReaderHelper.GetInfo(TempPath("缺失.pdf")));
    }

    [Fact]
    public void PdfWriter_SaveFromBitmaps_EmptyPages_ThrowsArgument()
    {
        // 回归锚定：零页 PDF 无法落盘（PDFsharp 对零页 Save 行为未定义），空序列须以明确的 ArgumentException 收场
        Assert.Throws<ArgumentException>(() =>
            PdfWriterHelper.SaveFromBitmaps(new Bitmap[0], TempPath("empty.pdf")));
    }

    #endregion

    #region Ofd

    [Fact]
    public void Ofd_WriteRead_RoundTrip_PreservesContent()
    {
        var document = new OfdDocument
        {
            Title = "检验报告",
            Author = "质量部",
            PageWidthMm = 210,
            PageHeightMm = 297
        };

        var page1 = document.AddPage()
            .Add(new OfdTextObject { X = 15, Y = 12, Width = 120, Height = 8, Text = "检验报告（{{No}}）", FontSizePt = 16 })
            .Add(new OfdLineObject { X = 15, Y = 22, Width = 180, Height = 0 })
            .Add(new OfdRectangleObject { X = 15, Y = 25, Width = 60, Height = 20, FillColor = "#F5F5F5" })
            .Add(new OfdImageObject { X = 150, Y = 25, Width = 30, Height = 30, ImageData = CreateTinyImageBytes() });
        var page2 = document.AddPage()
            .Add(new OfdTextObject { X = 15, Y = 12, Width = 120, Height = 8, Text = "第二页：附表", FontName = "黑体" });

        document.Attachments.Add(new OfdAttachment
        {
            Name = "原始数据",
            Description = "传感器采样值",
            Data = EncodingUtf8.GetBytes("sample,1,2,3")
        });
        document.AddAnnotation(pageIndex: 0, x: 20, y: 50, width: 40, height: 10, text: "此处需复核");

        string path = TempPath("检验报告.ofd");
        OfdWriter.Save(document, path);
        Assert.True(File.Exists(path));

        OfdDocument restored = OfdReader.Load(path);

        Assert.Equal("检验报告", restored.Title);
        Assert.Equal("质量部", restored.Author);
        Assert.Equal(210, restored.PageWidthMm, 1);
        Assert.Equal(297, restored.PageHeightMm, 1);
        Assert.Equal(2, restored.Pages.Count);

        // 第 1 页：文本 / 线 / 矩形 / 图片
        Assert.Equal(4, restored.Pages[0].Elements.Count);
        var text = Assert.IsType<OfdTextObject>(restored.Pages[0].Elements[0]);
        Assert.Equal("检验报告（{{No}}）", text.Text); // 注意：OFD 写读不做 {{}} 绑定，绑定发生在模板渲染层
        Assert.Equal(15, text.X, 1);
        Assert.Equal(16, text.FontSizePt, 0);           // pt ↔ mm 往返一致
        Assert.IsType<OfdLineObject>(restored.Pages[0].Elements[1]);
        var rect = Assert.IsType<OfdRectangleObject>(restored.Pages[0].Elements[2]);
        Assert.Equal("#F5F5F5", rect.FillColor);
        Assert.NotEmpty(Assert.IsType<OfdImageObject>(restored.Pages[0].Elements[3]).ImageData);

        // 第 2 页：黑体字体还原
        var page2Text = Assert.IsType<OfdTextObject>(restored.Pages[1].Elements[0]);
        Assert.Equal("黑体", page2Text.FontName);

        // 附件往返
        Assert.Single(restored.Attachments);
        Assert.Equal("原始数据", restored.Attachments[0].Name);
        Assert.Equal("sample,1,2,3", EncodingUtf8.GetString(restored.Attachments[0].Data));

        // 注释往返
        Assert.Single(restored.Annotations);
        Assert.Equal(0, restored.Annotations[0].PageIndex);
        Assert.Equal("此处需复核", restored.Annotations[0].Text);

        // 文本提取
        Assert.Contains("检验报告", restored.ExtractAllText());
        Assert.Contains("第二页", restored.ExtractAllText());
    }

    [Fact]
    public void Ofd_SaveEmptyDocument_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => OfdWriter.Save(new OfdDocument(), TempPath("empty.ofd")));
    }

    [Fact]
    public void Ofd_LoadInvalidFile_Throws()
    {
        string badPath = TempPath("bad.ofd");
        File.WriteAllText(badPath, "不是 ZIP");
        Assert.Throws<InvalidDataException>(() => OfdReader.Load(badPath));
        Assert.False(OfdReader.TryExtractAllText(badPath, out string text));
        Assert.Equal(string.Empty, text);
    }

    [Fact]
    public void OfdReader_TryLoad_FailurePaths_ReturnFalseWithoutThrow()
    {
        Assert.False(OfdReader.TryLoad(TempPath("缺失.ofd"), out OfdDocument? missingDoc));
        Assert.Null(missingDoc);

        string badPath = TempPath("不是zip.ofd");
        File.WriteAllText(badPath, "这不是 OFD");
        Assert.False(OfdReader.TryLoad(badPath, out OfdDocument? badDoc));
        Assert.Null(badDoc);

        string ofdPath = TempPath("合法.ofd");
        var document = new OfdDocument { Title = "TryLoad 正向" };
        document.AddPage().Add(new OfdTextObject { X = 10, Y = 10, Width = 50, Height = 8, Text = "ok" });
        OfdWriter.Save(document, ofdPath);
        Assert.True(OfdReader.TryLoad(ofdPath, out OfdDocument? loaded));
        Assert.NotNull(loaded);
        Assert.Equal("TryLoad 正向", loaded!.Title);
    }

    [Fact]
    public void OfdDocument_AddAnnotation_InvalidArguments_Throw()
    {
        var document = new OfdDocument();
        document.AddPage();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            document.AddAnnotation(pageIndex: -1, x: 0, y: 0, width: 1, height: 1, text: "a"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            document.AddAnnotation(pageIndex: 1, x: 0, y: 0, width: 1, height: 1, text: "a")); // 越界（仅 1 页）
        Assert.Throws<ArgumentException>(() =>
            document.AddAnnotation(pageIndex: 0, x: 0, y: 0, width: 1, height: 1, text: "   "));
    }

    [Fact]
    public void OfdWriter_AttachmentLoadSaveRoundTrip_FileNameNotNested()
    {
        // 历史 bug：读取侧把 FileLoc（"Attachs/Attach_1.bin"）整体存入 FileName，再保存会拼出
        // "Attachs/Attachs/Attach_1.bin" 逐次嵌套——写入器须剥目录消毒
        var document = new OfdDocument { Title = "附件往返" };
        document.AddPage().Add(new OfdTextObject { X = 10, Y = 10, Width = 50, Height = 8, Text = "附" });
        document.Attachments.Add(new OfdAttachment { Name = "原始数据", Data = EncodingUtf8.GetBytes("sample,1,2") });

        string path1 = TempPath("附件往返1.ofd");
        OfdWriter.Save(document, path1);
        OfdDocument reloaded = OfdReader.Load(path1);
        Assert.Contains("/", reloaded.Attachments[0].FileName); // 读取侧为包内路径
        string fileNameAfterFirstLoad = reloaded.Attachments[0].FileName;

        string path2 = TempPath("附件往返2.ofd");
        OfdWriter.Save(reloaded, path2); // Save 会就地消毒/重排模型（含剥目录），此后 reloaded 的 FileName 已是纯文件名
        OfdDocument reloaded2 = OfdReader.Load(path2);
        Assert.Equal(fileNameAfterFirstLoad, reloaded2.Attachments[0].FileName); // 包内路径不再嵌套
        Assert.Equal("sample,1,2", EncodingUtf8.GetString(reloaded2.Attachments[0].Data)); // 内容完好
        Assert.DoesNotContain("Attachs/Attachs", reloaded2.Attachments[0].FileName);
    }

    [Fact]
    public void OfdWriter_DuplicateAttachmentNamesAfterSanitize_GetDeduplicated()
    {
        // 回归锚定：不同目录同名附件（"a/x.bin" 与 "b/x.bin"）消毒后同名，ZIP 会出现重复条目名
        // （写入侧覆盖、读取侧丢失第二个附件）——NormalizeIds 须追加序号去重
        var document = new OfdDocument { Title = "附件同名" };
        document.AddPage();
        document.Attachments.Add(new OfdAttachment { Name = "甲", FileName = "dir1/x.bin", Data = new byte[] { 1 } });
        document.Attachments.Add(new OfdAttachment { Name = "乙", FileName = "dir2/x.bin", Data = new byte[] { 2 } });

        string path = TempPath("附件同名.ofd");
        OfdWriter.Save(document, path); // Save 就地规范化模型（含去重），此后 FileName 已是去重后的纯文件名
        Assert.Equal("x.bin", document.Attachments[0].FileName);
        Assert.Equal("x_1.bin", document.Attachments[1].FileName);

        OfdDocument reloaded = OfdReader.Load(path);
        Assert.Equal(2, reloaded.Attachments.Count);
        Assert.Equal(new byte[] { 1 }, reloaded.Attachments[0].Data);
        Assert.Equal(new byte[] { 2 }, reloaded.Attachments[1].Data);
    }

    #endregion

    private static readonly System.Text.Encoding EncodingUtf8 = System.Text.Encoding.UTF8;

    /// <summary>生成 1×1 红 PNG 的 Base64（模板内嵌图片测试用）。</summary>
    private static string CreateTinyImageBase64()
    {
        using var bitmap = new Bitmap(1, 1);
        bitmap.SetPixel(0, 0, Color.Red);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
    }

    /// <summary>生成 1×1 红 PNG 字节（OFD 图片对象测试用；写入器自动转码为 JPEG）。</summary>
    private static byte[] CreateTinyImageBytes()
    {
        using var bitmap = new Bitmap(1, 1);
        bitmap.SetPixel(0, 0, Color.Red);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
}
