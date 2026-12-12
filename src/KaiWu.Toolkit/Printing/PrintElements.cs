using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace KaiWu.Toolkit.Printing
{
/// <summary>文本元素：支持 {{字段名}} 数据绑定占位符（渲染时替换，未匹配字段替换为空串）。</summary>
public sealed class TextElement : PrintElement
{
    /// <summary>文本内容；可含 {{字段名}} 占位符（如 "订单号：{{OrderNo}}"）。</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>字体名（系统已安装字体），默认"宋体"。</summary>
    public string FontName { get; set; } = "宋体";

    /// <summary>字号（磅），默认 10.5（五号字）。</summary>
    public double FontSizePt { get; set; } = 10.5;

    /// <summary>是否加粗。</summary>
    public bool Bold { get; set; }

    /// <summary>是否斜体。</summary>
    public bool Italic { get; set; }

    /// <summary>水平对齐方式，默认左对齐。</summary>
    public TextAlignment Alignment { get; set; } = TextAlignment.Left;

    /// <summary>文字颜色（"#RRGGBB"），默认黑色。</summary>
    public string Color { get; set; } = "#000000";

    /// <summary>自动换行（超出元素宽度时折行），默认 true。</summary>
    public bool Wrap { get; set; } = true;

    /// <inheritdoc/>
    public override void Draw(Graphics graphics, IReadOnlyDictionary<string, string?>? data)
    {
        var style = FontStyle.Regular;
        if (Bold) style |= FontStyle.Bold;
        if (Italic) style |= FontStyle.Italic;

        using var brush = new SolidBrush(PrintColorHelper.ParseColor(Color));
        string text = PrintTemplateEngine.ResolvePlaceholders(Content, data);

        var rect = new RectangleF((float)X, (float)Y, (float)Math.Max(Width, 0.1), (float)Math.Max(Height, 0.1));
        var flags = StringFormatFlags.LineLimit | StringFormatFlags.NoClip;
        if (!Wrap) flags |= StringFormatFlags.NoWrap;

        // 字体名来自模板（可能由 JSON 外部载入）：未安装的字体回退系统默认字体，避免裸抛 GDI+ 异常打断整页渲染
        Font font;
        try
        {
            font = new Font(FontName, (float)FontSizePt, style, GraphicsUnit.Point);
        }
        catch (ArgumentException)
        {
            font = new Font(FontFamily.GenericSansSerif, (float)FontSizePt, style, GraphicsUnit.Point);
        }
        try
        {
            using (var format = new StringFormat(flags)
            {
                Alignment = Alignment switch
                {
                    TextAlignment.Center => StringAlignment.Center,
                    TextAlignment.Right => StringAlignment.Far,
                    _ => StringAlignment.Near
                }
            })
            {
                graphics.DrawString(text, font, brush, rect, format);
            }
        }
        finally
        {
            font.Dispose();
        }
    }
}

/// <summary>线元素：从 (X, Y) 画到 (X+Width, Y+Height)。</summary>
public sealed class LineElement : PrintElement
{
    /// <summary>线宽（毫米），默认 0.2。</summary>
    public double LineWidth { get; set; } = 0.2;

    /// <summary>线颜色（"#RRGGBB"），默认黑色。</summary>
    public string Color { get; set; } = "#000000";

    /// <inheritdoc/>
    public override void Draw(Graphics graphics, IReadOnlyDictionary<string, string?>? data)
    {
        using var pen = new Pen(PrintColorHelper.ParseColor(Color), (float)Math.Max(LineWidth, 0.01));
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.DrawLine(pen, (float)X, (float)Y, (float)(X + Width), (float)(Y + Height));
    }
}

/// <summary>矩形元素：可描边、可填充。</summary>
public sealed class RectangleElement : PrintElement
{
    /// <summary>边框宽（毫米），0 表示无边框。</summary>
    public double LineWidth { get; set; } = 0.2;

    /// <summary>边框颜色（"#RRGGBB"），默认黑色。</summary>
    public string StrokeColor { get; set; } = "#000000";

    /// <summary>填充颜色（"#RRGGBB" 或 "transparent"），默认透明。</summary>
    public string FillColor { get; set; } = "transparent";

    /// <inheritdoc/>
    public override void Draw(Graphics graphics, IReadOnlyDictionary<string, string?>? data)
    {
        var rect = new RectangleF((float)X, (float)Y, (float)Math.Max(Width, 0), (float)Math.Max(Height, 0));
        if (!PrintColorHelper.IsTransparent(FillColor))
        {
            using var fillBrush = new SolidBrush(PrintColorHelper.ParseColor(FillColor));
            graphics.FillRectangle(fillBrush, rect);
        }
        if (LineWidth > 0)
        {
            using var pen = new Pen(PrintColorHelper.ParseColor(StrokeColor), (float)LineWidth);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
        }
    }
}

/// <summary>图片元素：<see cref="ImagePath"/>（文件路径）与 <see cref="ImageData"/>（Base64）二选一，前者优先；拉伸铺满元素框。</summary>
public sealed class ImageElement : PrintElement
{
    /// <summary>图片文件路径（优先级高于 <see cref="ImageData"/>）。</summary>
    public string ImagePath { get; set; } = string.Empty;

    /// <summary>图片内容（Base64，允许带 data:image/jpeg;base64, 前缀），用于 JSON 模板内嵌。</summary>
    public string ImageData { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override void Draw(Graphics graphics, IReadOnlyDictionary<string, string?>? data)
    {
        Image? image = TryLoadImage();
        if (image is null) return; // 图片缺失/损坏：跳过该元素，不打断整页渲染

        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image, (float)X, (float)Y, (float)Math.Max(Width, 0.1), (float)Math.Max(Height, 0.1));
        }
        finally
        {
            image.Dispose();
        }
    }

    private Image? TryLoadImage()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(ImagePath) && File.Exists(ImagePath))
                return Image.FromFile(ImagePath);

            string base64 = ImageData.Trim();
            int commaIndex = base64.IndexOf(',');
            if (base64.StartsWith("data:image", StringComparison.OrdinalIgnoreCase) && commaIndex >= 0)
                base64 = base64.Substring(commaIndex + 1).Trim();
            if (base64.Length == 0)
                return null;

            byte[] bytes = Convert.FromBase64String(base64);
            // GDI+ 契约要求流在 Image 生命周期内保持打开——先在流存活期间解码，再经 Bitmap 拷贝与流解耦
            using var ms = new MemoryStream(bytes);
            using var decoded = Image.FromStream(ms);
            return new Bitmap(decoded);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>颜色解析工具（Printing 模块内部）。</summary>
internal static class PrintColorHelper
{
    /// <summary>解析 "#RRGGBB"；"transparent"/"none"/空串返回透明；非法值回退黑色。</summary>
    public static Color ParseColor(string color)
    {
        if (IsTransparent(color)) return Color.Transparent;
        try
        {
            return ColorTranslator.FromHtml(color);
        }
        catch
        {
            return Color.Black;
        }
    }

    /// <summary>是否透明色（"transparent"/"none"/空白）。</summary>
    public static bool IsTransparent(string color)
        => string.IsNullOrWhiteSpace(color)
           || color.Trim().Equals("transparent", StringComparison.OrdinalIgnoreCase)
           || color.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);
}
}
