using System;
using System.Collections.Generic;
using System.Linq;

namespace KaiWu.Toolkit.Ofd
{
/// <summary>OFD 页面对象基类：Boundary 定位（毫米，页面左上角为原点）。</summary>
public abstract class OfdElement
{
    /// <summary>对象 ID（写盘时按页自动重排；读取时为文件中的 ID）。</summary>
    public int Id { get; set; }

    /// <summary>左上角 X（毫米）。</summary>
    public double X { get; set; }

    /// <summary>左上角 Y（毫米）。</summary>
    public double Y { get; set; }

    /// <summary>宽（毫米；线对象为矢量 X 增量）。</summary>
    public double Width { get; set; }

    /// <summary>高（毫米；线对象为矢量 Y 增量）。</summary>
    public double Height { get; set; }
}

/// <summary>文本对象（字体取页面公共资源声明的系统字体，中文原生支持）。</summary>
public sealed class OfdTextObject : OfdElement
{
    /// <summary>文本内容。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>字体名（需系统已安装，默认宋体）。</summary>
    public string FontName { get; set; } = "宋体";

    /// <summary>字号（磅），默认 10.5；写入时换算为 OFD 的毫米字高。</summary>
    public double FontSizePt { get; set; } = 10.5;

    /// <summary>文字颜色（"#RRGGBB"），默认黑色。</summary>
    public string Color { get; set; } = "#000000";
}

/// <summary>矩形对象（可描边、可填充）。</summary>
public sealed class OfdRectangleObject : OfdElement
{
    /// <summary>边框宽（毫米），0 表示无边框。</summary>
    public double LineWidth { get; set; } = 0.2;

    /// <summary>边框颜色（"#RRGGBB"），默认黑色。</summary>
    public string StrokeColor { get; set; } = "#000000";

    /// <summary>填充颜色（"#RRGGBB" 或 "transparent"），默认透明。</summary>
    public string FillColor { get; set; } = "transparent";
}

/// <summary>线对象：从 (X, Y) 到 (X+Width, Y+Height)。</summary>
public sealed class OfdLineObject : OfdElement
{
    /// <summary>线宽（毫米），默认 0.2。</summary>
    public double LineWidth { get; set; } = 0.2;

    /// <summary>线颜色（"#RRGGBB"），默认黑色。</summary>
    public string Color { get; set; } = "#000000";
}

/// <summary>图片对象（JPEG 嵌入；<see cref="ImageData"/> 由写入器/读取器填充）。</summary>
public sealed class OfdImageObject : OfdElement
{
    /// <summary>图片二进制（JPEG 编码；写入时自动登记为文档多媒体资源）。</summary>
    public byte[] ImageData { get; set; } = Array.Empty<byte>();
}

/// <summary>文字注释（挂在指定页上，随文档存取）。</summary>
public sealed class OfdAnnotation
{
    /// <summary>注释 ID（写盘时自动重排）。</summary>
    public int Id { get; set; }

    /// <summary>所属页索引（0 起算）。</summary>
    public int PageIndex { get; set; }

    /// <summary>左上角 X（毫米）。</summary>
    public double X { get; set; }

    /// <summary>左上角 Y（毫米）。</summary>
    public double Y { get; set; }

    /// <summary>宽（毫米）。</summary>
    public double Width { get; set; }

    /// <summary>高（毫米）。</summary>
    public double Height { get; set; }

    /// <summary>注释内容。</summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>文档附件（任意二进制文件随 OFD 包内嵌，如原始数据、图纸）。</summary>
public sealed class OfdAttachment
{
    /// <summary>附件 ID（写盘时自动重排）。</summary>
    public int Id { get; set; }

    /// <summary>附件名（业务语义名，如 "称重原始数据"）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>说明（可空）。</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>包内文件名（写入时自动生成 Attach_N.<扩展名> 并消毒为纯文件名；读取时为实际包内路径，
    /// 再保存时写入器会剥掉目录部分，往返不嵌套）。</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>附件内容。</summary>
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

/// <summary>OFD 页面：对象列表按写入顺序渲染（后绘制覆盖先绘制）。</summary>
public sealed class OfdPage
{
    /// <summary>页面 ID（写盘固定按页序号 1 起算，写入器不读本属性；读取侧填充文件中的 ID 值）。</summary>
    public int Id { get; set; }

    /// <summary>页面对象列表。</summary>
    public List<OfdElement> Elements { get; set; } = new List<OfdElement>();

    /// <summary>追加对象（链式）。</summary>
    public OfdPage Add(OfdElement element)
    {
        if (element is null) throw new ArgumentNullException(nameof(element));
        Elements.Add(element);
        return this;
    }
}

/// <summary>
/// OFD 文档模型（GB/T 33190-2016 版式文档，ZIP+XML 零依赖实现）：
/// 多页 + 文本/图形/图片对象 + 附件 + 注释。一套 <see cref="OfdWriter"/>/<see cref="OfdReader"/> 存取；
/// 页面尺寸毫米制（A4 默认 210×297）。
/// </summary>
public sealed class OfdDocument
{
    /// <summary>文档标题（DocInfo，可空）。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>作者（DocInfo，可空）。</summary>
    public string Author { get; set; } = string.Empty;

    /// <summary>创建工具（DocInfo，可空）。</summary>
    public string Creator { get; set; } = "KaiWu.Toolkit";

    /// <summary>页宽（毫米），默认 210（A4 纵向）。</summary>
    public double PageWidthMm { get; set; } = 210;

    /// <summary>页高（毫米），默认 297（A4 纵向）。</summary>
    public double PageHeightMm { get; set; } = 297;

    /// <summary>页面列表（顺序即页序）。</summary>
    public List<OfdPage> Pages { get; set; } = new List<OfdPage>();

    /// <summary>文档附件列表。</summary>
    public List<OfdAttachment> Attachments { get; set; } = new List<OfdAttachment>();

    /// <summary>文字注释列表（跨页统一登记，按 <see cref="OfdAnnotation.PageIndex"/> 挂页）。</summary>
    public List<OfdAnnotation> Annotations { get; set; } = new List<OfdAnnotation>();

    /// <summary>新建一页并加入文档（链式）。</summary>
    public OfdPage AddPage()
    {
        var page = new OfdPage();
        Pages.Add(page);
        return page;
    }

    /// <summary>追加文字注释到指定页（链式）。</summary>
    /// <param name="pageIndex">页索引（0 起算，须已存在）。</param>
    public OfdDocument AddAnnotation(int pageIndex, double x, double y, double width, double height, string text)
    {
        if (pageIndex < 0 || pageIndex >= Pages.Count)
            throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, $"页索引必须在 0~{Pages.Count - 1} 之间。");
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("注释内容不能为空。", nameof(text));

        Annotations.Add(new OfdAnnotation
        {
            PageIndex = pageIndex,
            X = x,
            Y = y,
            Width = width,
            Height = height,
            Text = text
        });
        return this;
    }

    /// <summary>提取全部页面的文本（页间以换行连接；写入器/读取器通用）。</summary>
    public string ExtractAllText()
        => string.Join(Environment.NewLine, Pages.Select(page =>
            string.Join(Environment.NewLine, page.Elements.OfType<OfdTextObject>()
                .Select(textObject => textObject.Text))));
}
}
