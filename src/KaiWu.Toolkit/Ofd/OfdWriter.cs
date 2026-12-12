using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace KaiWu.Toolkit.Ofd
{
/// <summary>
/// OFD 写入器：把 <see cref="OfdDocument"/> 写为符合 GB/T 33190-2016 组织结构的 .ofd 文件
/// （ZIP 包：OFD.xml / Document.xml / PublicRes.xml / Pages / Attachs / Annots）。
/// <para>图片对象统一转 JPEG 登记；文本对象字体登记在公共资源（阅读器按名称取本机字体）；</para>
/// <para>兼容性提示：文本/图形/图片/附件/注释已按规格组织，建议用主流 OFD 阅读器实测确认展示效果。</para>
/// </summary>
public static class OfdWriter
{
    private static readonly XNamespace Ns = "http://www.ofdschema.org/ofd";

    /// <summary>写出 OFD 文件（已存在则覆盖）。</summary>
    /// <param name="document">OFD 文档模型。注意：写盘前会<b>就地规范化</b>该模型——未分配（≤0）的 Id 自动编号、
    /// 附件 FileName 消毒（剥目录/替换非法字符）与同名去重（追加 _1/_2 序号）。</param>
    /// <param name="path">目标 .ofd 路径。</param>
    public static void Save(OfdDocument document, string path)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("目标路径不能为空。", nameof(path));
        if (document.Pages.Count == 0)
            throw new InvalidOperationException("OFD 文档至少需要一页。");

        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        NormalizeIds(document);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        WriteOfdRoot(zip, document);
        WriteDocument(zip, document);
        WritePublicRes(zip, document);
        WritePages(zip, document);
        WriteAnnotations(zip, document);
        WriteAttachments(zip, document);
    }

    /// <summary>写盘前把未分配（≤0）的 Id 自动编号：附件 / 注释。已分配（&gt;0）的 Id 保持不变，
    /// 后续自动编号从已用最大 Id 之后继续，保证不冲突。附件 FileName 消毒为纯文件名（防包内路径穿越/往返嵌套）。</summary>
    private static void NormalizeIds(OfdDocument document)
    {
        int nextAttachmentId = 0;
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var attachment in document.Attachments)
        {
            if (attachment.Id <= 0)
                attachment.Id = ++nextAttachmentId;
            else
                nextAttachmentId = Math.Max(nextAttachmentId, attachment.Id);
            if (string.IsNullOrWhiteSpace(attachment.FileName))
                attachment.FileName = $"Attach_{attachment.Id}.bin";
            else
                attachment.FileName = SanitizeFileName(attachment.FileName);

            // 同名去重：不同目录的同名文件消毒后碰撞会产生重复 ZIP 条目名（写入侧覆盖、读取侧丢失第二个附件）
            if (!usedNames.Add(attachment.FileName))
            {
                string stem = System.IO.Path.GetFileNameWithoutExtension(attachment.FileName);
                string ext = System.IO.Path.GetExtension(attachment.FileName);
                int suffix = 1;
                while (!usedNames.Add($"{stem}_{suffix}{ext}"))
                    suffix++;
                attachment.FileName = $"{stem}_{suffix}{ext}";
            }
        }

        int nextAnnotationId = 0;
        foreach (var annotation in document.Annotations)
        {
            if (annotation.Id <= 0)
                annotation.Id = ++nextAnnotationId;
            else
                nextAnnotationId = Math.Max(nextAnnotationId, annotation.Id);
        }
    }

    /// <summary>附件包内文件名消毒：剥掉目录部分（读取侧可能存的是 "Attachs/Attach_1.bin" 包内路径，
    /// 不剥会导致 Load→Save 往返逐次嵌套）、拒绝 ".." 段并替换非法字符。</summary>
    private static string SanitizeFileName(string fileName)
    {
        string name = fileName.Replace('\\', '/');
        int lastSlash = name.LastIndexOf('/');
        if (lastSlash >= 0)
            name = name.Substring(lastSlash + 1);
        if (name.Length == 0 || name == "." || name == "..")
            return $"Attach_0.bin";
        foreach (char c in System.IO.Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    private static void WriteOfdRoot(ZipArchive zip, OfdDocument document)
    {
        string docId = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var root = new XElement(Ns + "OFD",
            new XAttribute("DocType", "OFD"),
            new XAttribute("Version", "2.0"),
            new XElement(Ns + "DocInfo",
                new XElement(Ns + "DocID", docId),
                new XElement(Ns + "Title", document.Title),
                new XElement(Ns + "Author", document.Author),
                new XElement(Ns + "Creator", document.Creator),
                new XElement(Ns + "CreationDate", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))),
            new XElement(Ns + "DocRoot", new XAttribute("DocRef", "Doc_0/Document.xml")));
        WriteXmlEntry(zip, "OFD.xml", root);
    }

    private static void WriteDocument(ZipArchive zip, OfdDocument document)
    {
        var root = new XElement(Ns + "Document",
            new XAttribute("Version", "2.0"),
            new XElement(Ns + "CommonData",
                new XElement(Ns + "PageArea",
                    new XAttribute("PhysicalBox", $"0 0 {Format(document.PageWidthMm)} {Format(document.PageHeightMm)}")),
                new XElement(Ns + "PublicRes", new XAttribute("RefId", "PublicRes"))),
            new XElement(Ns + "Pages",
                document.Pages.Select((page, index) => new XElement(Ns + "Page",
                    new XAttribute("ID", index + 1),
                    new XAttribute("BaseLoc", $"Pages/Page_{index}/Content.xml")))));

        if (document.Attachments.Count > 0)
        {
            root.Add(new XElement(Ns + "Attachments",
                document.Attachments.Select(attachment => new XElement(Ns + "Attachment",
                    new XAttribute("ID", attachment.Id),
                    new XAttribute("Name", attachment.Name),
                    new XAttribute("FileLoc", $"Attachs/{attachment.FileName}"),
                    string.IsNullOrEmpty(attachment.Description)
                        ? null
                        : new XElement(Ns + "Description", attachment.Description)))));
        }

        WriteXmlEntry(zip, "Doc_0/Document.xml", root);
    }

    private static void WritePublicRes(ZipArchive zip, OfdDocument document)
    {
        var fontNames = document.Pages
            .SelectMany(page => page.Elements)
            .OfType<OfdTextObject>()
            .Select(text => text.FontName)
            .Distinct()
            .ToList();
        if (fontNames.Count == 0) fontNames.Add("宋体");

        var multimedia = document.Pages
            .SelectMany(page => page.Elements)
            .OfType<OfdImageObject>()
            .Where(image => image.ImageData.Length > 0) // 与 WritePages 的资源编号口径一致（空图片两侧都不登记）
            .Select((image, index) => new { ResourceId = index + 1, image.ImageData })
            .ToList();

        var root = new XElement(Ns + "Res",
            new XElement(Ns + "Fonts",
                fontNames.Select((name, index) => new XElement(Ns + "Font",
                    new XAttribute("ID", index + 1),
                    new XAttribute("FontName", name)))));
        if (multimedia.Count > 0)
        {
            root.Add(new XElement(Ns + "MultiMedias",
                multimedia.Select(media => new XElement(Ns + "MultiMedia",
                    new XAttribute("ID", media.ResourceId),
                    new XAttribute("Type", "Image"),
                    new XAttribute("Format", "JPG"),
                    new XAttribute("FileLoc", $"Res/Image_{media.ResourceId - 1}.jpg")))));
        }

        WriteXmlEntry(zip, "Doc_0/PublicRes.xml", root);
    }

    private static void WritePages(ZipArchive zip, OfdDocument document)
    {
        // 字体表一次性计算（避免每个文本对象重扫全文档）；图片登记：跨页统一编号（与 PublicRes 的 MultiMedia 顺序一致）
        var fontNames = document.Pages
            .SelectMany(page => page.Elements)
            .OfType<OfdTextObject>()
            .Select(text => text.FontName)
            .Distinct()
            .ToList();
        if (fontNames.Count == 0) fontNames.Add("宋体");
        var fontIdByName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < fontNames.Count; i++)
            fontIdByName[fontNames[i]] = i + 1;

        int imageResourceIndex = 0;

        for (var pageIndex = 0; pageIndex < document.Pages.Count; pageIndex++)
        {
            var content = new XElement(Ns + "Content");
            int objectId = 0;

            foreach (var element in document.Pages[pageIndex].Elements)
            {
                objectId++;
                switch (element)
                {
                    case OfdTextObject text:
                        content.Add(BuildTextObject(objectId, text, fontId: fontIdByName.TryGetValue(text.FontName, out var fid) ? fid : 1));
                        break;

                    case OfdRectangleObject rect:
                        content.Add(BuildRectanglePath(objectId, rect));
                        break;

                    case OfdLineObject line:
                        content.Add(BuildLinePath(objectId, line));
                        break;

                    case OfdImageObject image when image.ImageData.Length > 0:
                        content.Add(new XElement(Ns + "ImageObject",
                            new XAttribute("ID", objectId),
                            new XAttribute("Boundary", Boundary(element)),
                            new XAttribute("ResourceID", ++imageResourceIndex)));
                        WriteImageEntry(zip, document, imageResourceIndex - 1, image.ImageData);
                        break;

                    case OfdImageObject _:
                        break; // 空图片跳过
                }
            }

            var pageRoot = new XElement(Ns + "Page", content);

            // 注释引用挂页
            var pageAnnotations = document.Annotations.Where(annotation => annotation.PageIndex == pageIndex).ToList();
            if (pageAnnotations.Count > 0)
            {
                pageRoot.Add(new XElement(Ns + "Annotations",
                    pageAnnotations.Select(annotation => new XElement(Ns + "Annotation",
                        new XAttribute("XMLLoc", $"Annots/Page_{pageIndex}/Annotation_{annotation.Id}.xml")))));
            }

            WriteXmlEntry(zip, $"Doc_0/Pages/Page_{pageIndex}/Content.xml", pageRoot);
        }
    }

    private static XElement BuildTextObject(int id, OfdTextObject text, int fontId)
    {
        // OFD 字号为毫米字高：pt → mm = pt * 25.4 / 72
        double sizeMm = text.FontSizePt * 25.4 / 72d;
        var color = OfdColorHelper.ToRgbTriplet(text.Color);

        return new XElement(Ns + "TextObject",
            new XAttribute("ID", id),
            new XAttribute("Boundary", Boundary(text)),
            new XAttribute("FontID", fontId),
            new XAttribute("Size", Format(sizeMm)),
            new XElement(Ns + "FillColor", new XElement(Ns + "Color",
                new XAttribute("Value", color),
                new XAttribute("Alpha", 255))),
            new XElement(Ns + "TextCode", text.Text));
    }

    private static XElement BuildRectanglePath(int id, OfdRectangleObject rect)
    {
        var pathObject = new XElement(Ns + "PathObject",
            new XAttribute("ID", id),
            new XAttribute("Boundary", Boundary(rect)));

        if (!OfdColorHelper.IsTransparent(rect.FillColor))
        {
            pathObject.Add(new XElement(Ns + "FillColor", new XElement(Ns + "Color",
                new XAttribute("Value", OfdColorHelper.ToRgbTriplet(rect.FillColor)),
                new XAttribute("Alpha", 255))));
        }
        if (rect.LineWidth > 0)
        {
            pathObject.Add(new XElement(Ns + "StrokeColor", new XElement(Ns + "Color",
                new XAttribute("Value", OfdColorHelper.ToRgbTriplet(rect.StrokeColor)),
                new XAttribute("Alpha", 255))));
        }

        pathObject.Add(new XElement(Ns + "Path",
            new XElement(Ns + "Move", new XAttribute("x", Format(rect.X)), new XAttribute("y", Format(rect.Y))),
            new XElement(Ns + "Line", new XAttribute("x", Format(rect.X + rect.Width)), new XAttribute("y", Format(rect.Y))),
            new XElement(Ns + "Line", new XAttribute("x", Format(rect.X + rect.Width)), new XAttribute("y", Format(rect.Y + rect.Height))),
            new XElement(Ns + "Line", new XAttribute("x", Format(rect.X)), new XAttribute("y", Format(rect.Y + rect.Height))),
            new XElement(Ns + "Close")));
        return pathObject;
    }

    private static XElement BuildLinePath(int id, OfdLineObject line)
    {
        var pathObject = new XElement(Ns + "PathObject",
            new XAttribute("ID", id),
            new XAttribute("Boundary", Boundary(line)),
            new XElement(Ns + "StrokeColor", new XElement(Ns + "Color",
                new XAttribute("Value", OfdColorHelper.ToRgbTriplet(line.Color)),
                new XAttribute("Alpha", 255))),
            new XElement(Ns + "Path",
                new XElement(Ns + "Move", new XAttribute("x", Format(line.X)), new XAttribute("y", Format(line.Y))),
                new XElement(Ns + "Line", new XAttribute("x", Format(line.X + line.Width)), new XAttribute("y", Format(line.Y + line.Height)))));
        return pathObject;
    }

    private static void WriteAnnotations(ZipArchive zip, OfdDocument document)
    {
        foreach (var group in document.Annotations.GroupBy(annotation => annotation.PageIndex))
        {
            foreach (var annotation in group)
            {
                var root = new XElement(Ns + "Annotation",
                    new XAttribute("ID", annotation.Id),
                    new XAttribute("Type", "Text"),
                    new XAttribute("Boundary", $"{Format(annotation.X)} {Format(annotation.Y)} {Format(annotation.Width)} {Format(annotation.Height)}"),
                    new XElement(Ns + "Contents", annotation.Text));
                WriteXmlEntry(zip, $"Doc_0/Annots/Page_{group.Key}/Annotation_{annotation.Id}.xml", root);
            }
        }
    }

    private static void WriteAttachments(ZipArchive zip, OfdDocument document)
    {
        foreach (var attachment in document.Attachments)
        {
            WriteBytesEntry(zip, $"Doc_0/Attachs/{attachment.FileName}", attachment.Data);
        }
    }

    private static void WriteImageEntry(ZipArchive zip, OfdDocument document, int index, byte[] imageData)
    {
        // 统一转 JPEG 登记：字节已是 JPEG（FF D8 FF 头）原样写入；否则经 GDI+ 解码转码。
        // 损坏/伪造图片字节会在本方法内抛 GDI+ 异常（GDI+ 对畸形图片常映射为 OutOfMemoryException，
        // 也可能 ArgumentException/InvalidOperationException），Save 为 Parse 风格直接向调用方抛出。
        byte[] payload = imageData;
        if (!(imageData.Length > 3 && imageData[0] == 0xFF && imageData[1] == 0xD8 && imageData[2] == 0xFF))
        {
            using var input = new MemoryStream(imageData);
            using var image = Image.FromStream(input);
            using var output = new MemoryStream();
            image.Save(output, ImageFormat.Jpeg);
            payload = output.ToArray();
        }
        WriteBytesEntry(zip, $"Doc_0/Res/Image_{index}.jpg", payload);
    }

    private static string Boundary(OfdElement element)
        => $"{Format(element.X)} {Format(element.Y)} {Format(element.Width)} {Format(element.Height)}";

    private static void WriteXmlEntry(ZipArchive zip, string entryPath, XElement root)
    {
        var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        root.Save(entryStream);
    }

    private static void WriteBytesEntry(ZipArchive zip, string entryPath, byte[] data)
    {
        var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        entryStream.Write(data, 0, data.Length);
    }

    private static string Format(double value)
        => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>OFD 颜色工具（模块内部）。</summary>
internal static class OfdColorHelper
{
    /// <summary>"#RRGGBB" → OFD 颜色三元组字符串 "R G B"（0~255）。</summary>
    public static string ToRgbTriplet(string color)
    {
        Color parsed = Parse(color);
        return $"{parsed.R} {parsed.G} {parsed.B}";
    }

    /// <summary>"R G B"（0~255 三元组）→ "#RRGGBB"。</summary>
    public static string ToHexTriplet(string triplet)
    {
        // 与读取侧 SplitBoundary 同口径：容忍连续空格/制表符（第三方 OFD 产出常见），空段剔除防错位
        string[] parts = triplet.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return "#000000";
        int r = int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rv) ? Clamp255(rv) : 0;
        int g = int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gv) ? Clamp255(gv) : 0;
        int b = int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bv) ? Clamp255(bv) : 0;
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static int Clamp255(int value) => value < 0 ? 0 : value > 255 ? 255 : value;

    public static bool IsTransparent(string color)
        => string.IsNullOrWhiteSpace(color)
           || color.Trim().Equals("transparent", StringComparison.OrdinalIgnoreCase)
           || color.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    public static Color Parse(string color)
    {
        if (IsTransparent(color)) return Color.Transparent;
        try
        {
            return System.Drawing.ColorTranslator.FromHtml(color);
        }
        catch
        {
            return Color.Black;
        }
    }
}
}
