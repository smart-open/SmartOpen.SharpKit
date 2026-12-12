using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KaiWu.Toolkit.Json;

namespace KaiWu.Toolkit.Printing
{
/// <summary>
/// 打印模板：页面尺寸（毫米）+ 元素列表（<see cref="PrintElement"/>，含 {{字段}} 数据绑定）。
/// 支持代码声明式构建，也可 JSON 序列化外置保存/加载（元素按 "type" 判别值多态序列化）。
/// 一套模板由 <see cref="PrintTemplateEngine"/> 统一渲染到 打印（PrintDocument）/ 图片（Bitmap）/
/// PDF；OFD 无模板直出 API，可经 <see cref="KaiWu.Toolkit.Ofd.OfdImageObject"/> 图片页手工组装。
/// </summary>
public sealed class PrintTemplate
{
    /// <summary>模板名（落 JSON/日志用，可空）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>页宽（毫米），默认 210（A4 纵向）。</summary>
    public double PageWidthMm { get; set; } = 210;

    /// <summary>页高（毫米），默认 297（A4 纵向）。</summary>
    public double PageHeightMm { get; set; } = 297;

    /// <summary>模板元素列表（渲染顺序 = 列表顺序，后绘制的覆盖先绘制的）。</summary>
    public List<PrintElement> Elements { get; set; } = new List<PrintElement>();

    /// <summary>追加元素（链式）。</summary>
    public PrintTemplate Add(PrintElement element)
    {
        if (element is null) throw new ArgumentNullException(nameof(element));
        Elements.Add(element);
        return this;
    }

    /// <summary>按模板页面尺寸创建自定义纸张的 PrintDocument 页面设置值（毫米）。</summary>
    public (double WidthMm, double HeightMm) PageSize => (PageWidthMm, PageHeightMm);

    /// <summary>模板 → JSON（元素按 type 判别值多态序列化，缩进排版）。</summary>
    public string ToJson() => JsonHelper.ToJson(this, indented: true) ?? string.Empty;

    /// <summary>JSON → 模板（Try 语义：null/格式错返回 null，不抛异常）。</summary>
    public static PrintTemplate? FromJson(string? json) => JsonHelper.TryFromJson<PrintTemplate>(json, out var template) ? template : null;

    /// <summary>模板保存到 JSON 文件（UTF-8）。</summary>
    public void Save(string path)
        => File.WriteAllText(path, ToJson(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    /// <summary>从 JSON 文件加载模板；文件不存在/解析失败返回 null，原因写 <see cref="System.Diagnostics.Trace"/>。</summary>
    public static PrintTemplate? Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                System.Diagnostics.Trace.WriteLine($"模板文件不存在：{path}", "KaiWu.Printing");
                return null;
            }
            return FromJson(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"模板加载失败：{path}，{ex.Message}", "KaiWu.Printing");
            return null;
        }
    }
}
}
