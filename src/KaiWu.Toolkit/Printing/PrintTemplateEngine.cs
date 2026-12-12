using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Printing
{
/// <summary>
/// 打印模板渲染引擎：把 <see cref="PrintTemplate"/> + 字段绑定数据渲染到画布。
/// 三条输出路径共用本引擎：<see cref="RenderToBitmaps"/>（图片，进而导出 PDF/OFD）、
/// <see cref="PrintHelper.PrintTemplate"/>（直接打印）、WinForms 预览。
/// <para>字段绑定：元素文本中的 {{字段名}} 用数据字典替换（键不区分大小写；缺失字段替换为空串）。</para>
/// </summary>
public static class PrintTemplateEngine
{
    private static readonly Regex PlaceholderRegex = new Regex(@"\{\{\s*(?<name>[^{}\s]+)\s*\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>默认渲染 DPI（300 = 办公打印质量，A4 约 2480×3508 像素）。</summary>
    public const float DefaultDpi = 300f;

    /// <summary>把占位符替换为绑定数据；data 可空（占位符全部替换为空串）。</summary>
    public static string ResolvePlaceholders(string? content, IReadOnlyDictionary<string, string?>? data)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        if (data is null || data.Count == 0)
            return PlaceholderRegex.Replace(content, string.Empty);

        return PlaceholderRegex.Replace(content, match =>
        {
            string name = match.Groups["name"].Value;
            // 键不区分大小写（数据字典可能由调用方任意构造，不能依赖其比较器）
            foreach (var pair in data)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                    return pair.Value ?? string.Empty;
            }
            return string.Empty;
        });
    }

    /// <summary>把任意对象展开为字段字典（public 属性/字段，值经 InvariantCulture 字符串化）。
    /// 复用 <see cref="ObjectConverterHelper.ToDictionary"/> 的转换口径。</summary>
    public static Dictionary<string, string?> Bind(object? dataSource)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (dataSource is null) return result;

        if (dataSource is IDictionary<string, string?> stringDict)
        {
            foreach (var pair in stringDict) result[pair.Key] = pair.Value;
            return result;
        }
        if (dataSource is IDictionary<string, object?> objectDict)
        {
            foreach (var pair in objectDict) result[pair.Key] = Stringify(pair.Value);
            return result;
        }

        foreach (var pair in ObjectConverterHelper.ToDictionary(dataSource))
            result[pair.Key] = pair.Value;
        return result;
    }

    /// <summary>渲染模板为位图页列表（每页一张，白底；DPI 越高像素越多、打印/导出越清晰）。
    /// 返回的列表及其中每张 <see cref="Bitmap"/> 均由调用方负责 Dispose（异常路径本方法自行清理，不留泄漏）。</summary>
    /// <param name="template">打印模板。</param>
    /// <param name="dataSource">字段绑定数据（对象/字典均可，见 <see cref="Bind"/>），可空。</param>
    /// <param name="dpi">渲染分辨率，默认 300。</param>
    public static List<Bitmap> RenderToBitmaps(PrintTemplate template, object? dataSource = null, float dpi = DefaultDpi)
    {
        if (template is null) throw new ArgumentNullException(nameof(template));
        if (dpi < 10 || float.IsNaN(dpi) || float.IsInfinity(dpi))
            throw new ArgumentOutOfRangeException(nameof(dpi), dpi, "DPI 必须为不小于 10 的有限正数。");

        var data = Bind(dataSource);
        var bitmaps = new List<Bitmap>();

        foreach (var pageElements in SplitPages(template))
        {
            try
            {
                int widthPx = MillimeterToPixels(template.PageWidthMm, dpi);
                int heightPx = MillimeterToPixels(template.PageHeightMm, dpi);
                var bitmap = new Bitmap(widthPx, heightPx, PixelFormat.Format32bppArgb);
                bitmap.SetResolution(dpi, dpi); // 关键：像素尺寸按 dpi 计算，位图分辨率也必须一致，否则 mm 映射漂移
                bitmaps.Add(bitmap);

                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.PageUnit = GraphicsUnit.Millimeter;
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    graphics.Clear(Color.White);

                    foreach (var element in pageElements)
                    {
                        if (element.Visible)
                            element.Draw(graphics, data);
                    }
                }
            }
            catch
            {
                // 渲染中途失败（如非法字体/字号参数）：释放本方法已产出的全部位图（含当前页）后再抛出
                foreach (var created in bitmaps)
                    created.Dispose();
                throw;
            }
        }
        return bitmaps;
    }

    /// <summary>把模板页渲染到已配置好毫米坐标系的外部画布（打印/预览共用入口）。</summary>
    /// <param name="graphics">画布（调用方设置 PageUnit 与页面原点）。</param>
    /// <param name="template">打印模板。</param>
    /// <param name="dataSource">字段绑定数据，可空。</param>
    public static void DrawPage(Graphics graphics, PrintTemplate template, object? dataSource = null)
    {
        if (graphics is null) throw new ArgumentNullException(nameof(graphics));
        if (template is null) throw new ArgumentNullException(nameof(template));

        var data = Bind(dataSource);
        foreach (var element in template.Elements)
        {
            if (element.Visible)
                element.Draw(graphics, data);
        }
    }

    /// <summary>当前模板仅单页（元素都在一页上）；预留分页扩展（页符元素后续版本提供），现返回单页列表。</summary>
    private static List<List<PrintElement>> SplitPages(PrintTemplate template)
    {
        return new List<List<PrintElement>> { template.Elements };
    }

    internal static double PixelsToMillimeter(int pixels, float dpi)
        => pixels * 25.4 / dpi;

    internal static int MillimeterToPixels(double millimeters, float dpi)
        => (int)Math.Round(millimeters / 25.4 * dpi);

    private static string? Stringify(object? value)
    {
        if (value is null) return null;
        if (value is string s) return s;
        if (value is IFormattable formattable)
            return formattable.ToString(null, CultureInfo.InvariantCulture);
        return value.ToString();
    }
}
}
