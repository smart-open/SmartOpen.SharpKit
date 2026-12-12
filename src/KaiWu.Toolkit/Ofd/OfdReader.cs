using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace KaiWu.Toolkit.Ofd
{
/// <summary>
/// OFD 读取器：解析 GB/T 33190-2016 组织的 .ofd 文件（ZIP 包）为 <see cref="OfdDocument"/> 模型。
/// 支持页面/文本/图形（矩形/线）/图片对象、附件（含内容提取）、文字注释。
/// 失败抛异常口径：路径为空抛 <see cref="ArgumentException"/>、文件不存在抛 <see cref="FileNotFoundException"/>、
/// 非 ZIP/缺 OFD.xml 抛 <see cref="InvalidDataException"/>、ZIP 内 XML 畸形抛 <see cref="System.Xml.XmlException"/>、
/// ZIP 数据损坏抛 <see cref="InvalidDataException"/>/<see cref="IOException"/> 系（CRC/压缩流损坏走 InvalidDataException）；
/// 非抛语义见 <see cref="TryLoad(string, out OfdDocument)"/>。
/// </summary>
public static class OfdReader
{
    private const string OfdNamespace = "http://www.ofdschema.org/ofd";

    /// <summary>读取 OFD 文件为文档模型（图片对象会加载其字节；附件内容全部载入内存）。</summary>
    /// <param name="path">.ofd 文件路径。</param>
    public static OfdDocument Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("OFD 路径不能为空。", nameof(path));
        if (!File.Exists(path)) throw new FileNotFoundException("OFD 文件不存在。", path);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read);
        return Load(stream);
    }

    /// <summary>Try 语义读取 OFD 文件：文件不存在/非 ZIP/缺关键 XML/XML 畸形等失败返回 false（原因写 Trace），不抛异常。</summary>
    /// <param name="path">.ofd 文件路径。</param>
    /// <param name="document">成功时输出文档模型；失败为 null。</param>
    public static bool TryLoad(string path, out OfdDocument? document)
    {
        try
        {
            document = Load(path);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is System.Xml.XmlException
            || ex is ArgumentException || ex is NotSupportedException
            || ex is FormatException || ex is OverflowException)
        {
            System.Diagnostics.Trace.WriteLine($"OFD 读取失败：{path}，{ex.Message}", "KaiWu.Ofd");
            document = null;
            return false;
        }
    }

    /// <summary>从流读取 OFD 文档。</summary>
    public static OfdDocument Load(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));

        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        ZipArchiveEntry? ofdRoot = FindEntry(zip, "OFD.xml")
            ?? throw new InvalidDataException("不是有效的 OFD 文件：缺少 OFD.xml。");

        XElement ofdXml = LoadXml(ofdRoot);
        string? docRef = ofdXml.Elements().FirstOrDefault(e => e.Name.LocalName == "DocRoot")?
            .Attribute("DocRef")?.Value;
        if (docRef is null || docRef.Length == 0)
            throw new InvalidDataException("OFD.xml 缺少 DocRoot/DocRef。");

        ZipArchiveEntry? documentEntry = FindEntry(zip, docRef)
            ?? throw new InvalidDataException($"OFD 文件缺少文档定义：{docRef}");
        XElement documentXml = LoadXml(documentEntry);

        string documentDir = GetEntryDirectory(docRef);
        var result = new OfdDocument();

        XElement? docInfo = ofdXml.Elements().FirstOrDefault(e => e.Name.LocalName == "DocInfo");
        result.Title = docInfo?.Elements().FirstOrDefault(e => e.Name.LocalName == "Title")?.Value ?? string.Empty;
        result.Author = docInfo?.Elements().FirstOrDefault(e => e.Name.LocalName == "Author")?.Value ?? string.Empty;
        result.Creator = docInfo?.Elements().FirstOrDefault(e => e.Name.LocalName == "Creator")?.Value ?? string.Empty;

        // 页面尺寸
        XElement? pageArea = documentXml.Elements().FirstOrDefault(e => e.Name.LocalName == "CommonData")?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "PageArea");
        string? physicalBox = pageArea?.Attribute("PhysicalBox")?.Value;
        if (physicalBox != null && physicalBox.Length > 0)
        {
            double[] box = ParseDoubles(physicalBox);
            if (box.Length == 4)
            {
                result.PageWidthMm = box[2];
                result.PageHeightMm = box[3];
            }
        }

        // 公共资源：字体 / 多媒体（图片）
        Dictionary<int, string> fontNames = LoadFonts(zip, documentDir, documentXml);
        Dictionary<int, string> multimediaFiles = LoadMultimedia(zip, documentDir, documentXml);

        // 页面对象 + 注释（注释引用在 Content.xml 的 Page 元素下）
        XElement? pages = documentXml.Elements().FirstOrDefault(e => e.Name.LocalName == "Pages");
        foreach (XElement pageNode in pages?.Elements().Where(e => e.Name.LocalName == "Page") ?? Enumerable.Empty<XElement>())
        {
            string? baseLoc = pageNode.Attribute("BaseLoc")?.Value;
            ZipArchiveEntry? contentEntry = baseLoc == null ? null : FindEntry(zip, JoinPath(documentDir, baseLoc));
            var page = new OfdPage { Id = ParseInt(pageNode.Attribute("ID")?.Value) };
            int pageIndex = result.Pages.Count;
            if (contentEntry != null)
                ParsePageContent(LoadXml(contentEntry), page, pageIndex, result, fontNames, multimediaFiles, zip, documentDir);
            result.Pages.Add(page);
        }

        // 附件
        XElement? attachments = documentXml.Elements().FirstOrDefault(e => e.Name.LocalName == "Attachments");
        foreach (XElement attachmentNode in attachments?.Elements().Where(e => e.Name.LocalName == "Attachment") ?? Enumerable.Empty<XElement>())
        {
            string? fileLoc = attachmentNode.Attribute("FileLoc")?.Value;
            var attachment = new OfdAttachment
            {
                Id = ParseInt(attachmentNode.Attribute("ID")?.Value),
                Name = attachmentNode.Attribute("Name")?.Value ?? string.Empty,
                Description = attachmentNode.Elements().FirstOrDefault(e => e.Name.LocalName == "Description")?.Value ?? string.Empty,
                FileName = fileLoc ?? string.Empty
            };
            ZipArchiveEntry? fileEntry = fileLoc == null ? null : FindEntry(zip, JoinPath(documentDir, fileLoc));
            if (fileEntry != null)
            {
                using var entryStream = fileEntry.Open();
                using var memory = new MemoryStream();
                entryStream.CopyTo(memory);
                attachment.Data = memory.ToArray();
            }
            result.Attachments.Add(attachment);
        }

        return result;
    }

    /// <summary>提取全部页文本（Try 语义：失败返回 false，原因写 Trace）。</summary>
    public static bool TryExtractAllText(string path, out string text)
    {
        try
        {
            text = Load(path).ExtractAllText();
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"OFD 文本提取失败：{path}，{ex.Message}", "KaiWu.Ofd");
            text = string.Empty;
            return false;
        }
    }

    private static void ParsePageContent(XElement pageXml, OfdPage page, int pageIndex, OfdDocument result,
        Dictionary<int, string> fontNames, Dictionary<int, string> multimediaFiles,
        ZipArchive zip, string documentDir)
    {
        XElement? content = pageXml.Elements().FirstOrDefault(e => e.Name.LocalName == "Content");
        if (content != null)
        {
            int nextId = 0;
            foreach (XElement node in content.Elements())
        {
            switch (node.Name.LocalName)
            {
                case "TextObject":
                    page.Elements.Add(ParseTextObject(node, fontNames, ++nextId));
                    break;

                case "PathObject":
                    var pathElement = ParsePathObject(node, ++nextId);
                    if (pathElement != null) page.Elements.Add(pathElement);
                    break;

                case "ImageObject":
                    var imageObject = new OfdImageObject
                    {
                        Id = ParseInt(node.Attribute("ID")?.Value) == 0 ? nextId + 1 : ParseInt(node.Attribute("ID")?.Value),
                        X = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 0), 0),
                        Y = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 1), 0),
                        Width = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 2), 0),
                        Height = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 3), 0)
                    };
                    nextId = imageObject.Id;
                    int resourceId = ParseInt(node.Attribute("ResourceID")?.Value);
                    if (multimediaFiles.TryGetValue(resourceId, out string? fileLoc))
                    {
                        ZipArchiveEntry? imageEntry = FindEntry(zip, JoinPath(documentDir, fileLoc));
                        if (imageEntry != null)
                        {
                            using var entryStream = imageEntry.Open();
                            using var memory = new MemoryStream();
                            entryStream.CopyTo(memory);
                            imageObject.ImageData = memory.ToArray();
                        }
                        else
                        {
                            System.Diagnostics.Trace.WriteLine(
                                $"OFD 图片资源条目缺失：{JoinPath(documentDir, fileLoc)}（ResourceID={resourceId}），该图片对象将为空。", "KaiWu.Ofd");
                        }
                    }
                    else
                    {
                        System.Diagnostics.Trace.WriteLine(
                            $"OFD ResourceID={resourceId} 未在多媒体资源表中登记，该图片对象将为空。", "KaiWu.Ofd");
                    }
                    page.Elements.Add(imageObject);
                    break;
            }
            }
        }

        // 注释引用（Page 元素下的 Annotations）
        XElement? annotations = pageXml.Elements().FirstOrDefault(e => e.Name.LocalName == "Annotations");
        foreach (XElement annotationRef in annotations?.Elements().Where(e => e.Name.LocalName == "Annotation") ?? Enumerable.Empty<XElement>())
        {
            string? xmlLoc = annotationRef.Attribute("XMLLoc")?.Value;
            ZipArchiveEntry? annotationEntry = xmlLoc == null ? null : FindEntry(zip, JoinPath(documentDir, xmlLoc));
            if (annotationEntry == null) continue;
            XElement annotationXml = LoadXml(annotationEntry);
            result.Annotations.Add(new OfdAnnotation
            {
                Id = ParseInt(annotationXml.Attribute("ID")?.Value),
                PageIndex = pageIndex,
                X = ParseDouble(SplitBoundary(annotationXml.Attribute("Boundary")?.Value, 0), 0),
                Y = ParseDouble(SplitBoundary(annotationXml.Attribute("Boundary")?.Value, 1), 0),
                Width = ParseDouble(SplitBoundary(annotationXml.Attribute("Boundary")?.Value, 2), 0),
                Height = ParseDouble(SplitBoundary(annotationXml.Attribute("Boundary")?.Value, 3), 0),
                Text = annotationXml.Elements().FirstOrDefault(e => e.Name.LocalName == "Contents")?.Value ?? string.Empty
            });
        }
    }

    private static OfdTextObject ParseTextObject(XElement node, Dictionary<int, string> fontNames, int fallbackId)
    {
        int fontId = ParseInt(node.Attribute("FontID")?.Value);
        string fontName = fontNames.TryGetValue(fontId, out var name) ? name : "宋体";
        double sizeMm = ParseDouble(node.Attribute("Size")?.Value, 10.5 * 25.4 / 72d);

        string color = "#000000";
        XElement? fillColor = node.Elements().FirstOrDefault(e => e.Name.LocalName == "FillColor");
        string? colorValue = fillColor?.Elements().FirstOrDefault(e => e.Name.LocalName == "Color")?.Attribute("Value")?.Value;
        if (colorValue != null && colorValue.Length > 0)
            color = OfdColorHelper.ToHexTriplet(colorValue);

        return new OfdTextObject
        {
            Id = ParseInt(node.Attribute("ID")?.Value) == 0 ? fallbackId : ParseInt(node.Attribute("ID")?.Value),
            X = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 0), 0),
            Y = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 1), 0),
            Width = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 2), 0),
            Height = ParseDouble(SplitBoundary(node.Attribute("Boundary")?.Value, 3), 0),
            FontName = fontName,
            FontSizePt = sizeMm * 72d / 25.4,
            Color = color,
            Text = node.Elements().FirstOrDefault(e => e.Name.LocalName == "TextCode")?.Value ?? string.Empty
        };
    }

    private static OfdElement? ParsePathObject(XElement node, int fallbackId)
    {
        XElement? path = node.Elements().FirstOrDefault(e => e.Name.LocalName == "Path");
        if (path == null) return null;

        var points = new List<(double X, double Y)>();
        foreach (XElement command in path.Elements())
        {
            switch (command.Name.LocalName)
            {
                case "Move":
                case "Line":
                    points.Add((ParseDouble(command.Attribute("x")?.Value, 0), ParseDouble(command.Attribute("y")?.Value, 0)));
                    break;
            }
        }
        if (points.Count == 0) return null;

        double minX = points.Min(point => point.X);
        double minY = points.Min(point => point.Y);
        double maxX = points.Max(point => point.X);
        double maxY = points.Max(point => point.Y);

        string strokeColor = "#000000";
        XElement? stroke = node.Elements().FirstOrDefault(e => e.Name.LocalName == "StrokeColor");
        string? strokeValue = stroke?.Elements().FirstOrDefault(e => e.Name.LocalName == "Color")?.Attribute("Value")?.Value;
        if (strokeValue != null && strokeValue.Length > 0) strokeColor = OfdColorHelper.ToHexTriplet(strokeValue);

        if (points.Count == 2)
        {
            return new OfdLineObject
            {
                Id = fallbackId,
                X = points[0].X,
                Y = points[0].Y,
                Width = points[1].X - points[0].X,
                Height = points[1].Y - points[0].Y,
                Color = strokeColor
            };
        }

        string fillColor = "transparent";
        XElement? fill = node.Elements().FirstOrDefault(e => e.Name.LocalName == "FillColor");
        string? fillValue = fill?.Elements().FirstOrDefault(e => e.Name.LocalName == "Color")?.Attribute("Value")?.Value;
        if (fillValue != null && fillValue.Length > 0) fillColor = OfdColorHelper.ToHexTriplet(fillValue);

        return new OfdRectangleObject
        {
            Id = fallbackId,
            X = minX,
            Y = minY,
            Width = maxX - minX,
            Height = maxY - minY,
            StrokeColor = strokeColor,
            FillColor = fillColor
        };
    }

    private static Dictionary<int, string> LoadFonts(ZipArchive zip, string documentDir, XElement documentXml)
    {
        var fonts = new Dictionary<int, string>();
        ZipArchiveEntry? resEntry = ResolveResEntry(zip, documentDir, documentXml);
        if (resEntry == null) return fonts;

        XElement resXml = LoadXml(resEntry);
        foreach (XElement font in resXml.Elements().FirstOrDefault(e => e.Name.LocalName == "Fonts")?
            .Elements().Where(e => e.Name.LocalName == "Font") ?? Enumerable.Empty<XElement>())
        {
            int id = ParseInt(font.Attribute("ID")?.Value);
            if (id > 0) fonts[id] = font.Attribute("FontName")?.Value ?? "宋体";
        }
        return fonts;
    }

    private static Dictionary<int, string> LoadMultimedia(ZipArchive zip, string documentDir, XElement documentXml)
    {
        var multimedia = new Dictionary<int, string>();
        ZipArchiveEntry? resEntry = ResolveResEntry(zip, documentDir, documentXml);
        if (resEntry == null) return multimedia;

        XElement resXml = LoadXml(resEntry);
        foreach (XElement media in resXml.Elements().FirstOrDefault(e => e.Name.LocalName == "MultiMedias")?
            .Elements().Where(e => e.Name.LocalName == "MultiMedia") ?? Enumerable.Empty<XElement>())
        {
            int id = ParseInt(media.Attribute("ID")?.Value);
            string? fileLoc = media.Attribute("FileLoc")?.Value;
            if (id > 0 && fileLoc != null && fileLoc.Length > 0) multimedia[id] = fileLoc;
        }
        return multimedia;
    }

    /// <summary>解析文档的公共资源文件：RefId/ResID 既可能是包内路径，也可能是"ID"（按约定补 .xml 再试）。</summary>
    private static ZipArchiveEntry? ResolveResEntry(ZipArchive zip, string documentDir, XElement documentXml)
    {
        XElement? publicResRef = documentXml.Elements().FirstOrDefault(e => e.Name.LocalName == "CommonData")?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "PublicRes");
        string? refId = publicResRef?.Attribute("RefId")?.Value
                        ?? publicResRef?.Attribute("ResID")?.Value;
        if (refId is null || refId.Length == 0) return null;

        return FindEntry(zip, JoinPath(documentDir, refId))
               ?? FindEntry(zip, JoinPath(documentDir, refId + ".xml"));
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive zip, string entryPath)
    {
        string normalized = entryPath.Replace('\\', '/').TrimStart('/');
        return zip.GetEntry(normalized)
               ?? zip.Entries.FirstOrDefault(entry =>
                   string.Equals(entry.FullName.Replace('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string JoinPath(string directory, string relative)
    {
        if (string.IsNullOrEmpty(relative))
            return directory;
        // 规范允许以 "/" 开头的包根绝对定位：不再拼接目录，避免 "Doc_0//Doc_0/..." 双前缀找不到条目
        string normalized = relative.Replace('\\', '/').TrimStart('/');
        return string.IsNullOrEmpty(directory) ? normalized : $"{directory.TrimEnd('/')}/{normalized}";
    }

    private static string GetEntryDirectory(string entryPath)
    {
        int lastSlash = entryPath.Replace('\\', '/').LastIndexOf('/');
        return lastSlash < 0 ? string.Empty : entryPath.Substring(0, lastSlash);
    }

    private static XElement LoadXml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XElement.Load(stream);
    }

    private static string SplitBoundary(string? boundary, int index)
    {
        if (boundary is null || boundary.Length == 0) return "0";
        // 容忍第三方工具产出的连续空格/制表符（"0  0 210 297"），空段剔除防坐标错位
        string[] parts = boundary.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return index < parts.Length ? parts[index] : "0";
    }

    private static double[] ParseDoubles(string value)
        => value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(part => ParseDouble(part, 0)).ToArray();

    private static double ParseDouble(string? value, double defaultValue)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : defaultValue;

    private static int ParseInt(string? value)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;
}
}
