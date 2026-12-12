using System;
using System.Collections.Generic;
using KaiWu.Toolkit.Json;

namespace KaiWu.Toolkit.Printing
{
/// <summary>文本水平对齐方式（<see cref="TextElement.Alignment"/> 取值）。</summary>
public enum TextAlignment
{
    /// <summary>左对齐（默认）。</summary>
    Left = 0,

    /// <summary>水平居中。</summary>
    Center = 1,

    /// <summary>右对齐。</summary>
    Right = 2
}

/// <summary>
/// 打印模板元素基类：以毫米为单位在页面上定位，子类按判别值序列化为 JSON（"type" 字段，
/// 经 <see cref="JsonSubTypeAttribute"/>，模板可直接 <c>JsonHelper.FromJson&lt;PrintTemplate&gt;</c> 反序列化）。
/// 坐标系：页面左上角为原点，X 向右、Y 向下。
/// </summary>
[JsonDiscriminator("type")]
[JsonSubType(typeof(TextElement), "text")]
[JsonSubType(typeof(LineElement), "line")]
[JsonSubType(typeof(RectangleElement), "rect")]
[JsonSubType(typeof(ImageElement), "image")]
public abstract class PrintElement
{
    /// <summary>元素名（仅用于 JSON 可读性与日志定位，可空）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>元素左上角 X（毫米）。</summary>
    public double X { get; set; }

    /// <summary>元素左上角 Y（毫米）。</summary>
    public double Y { get; set; }

    /// <summary>元素宽度（毫米；线元素为矢量 X 增量）。</summary>
    public double Width { get; set; }

    /// <summary>元素高度（毫米；线元素为矢量 Y 增量）。</summary>
    public double Height { get; set; }

    /// <summary>是否参与渲染（false 时跳过，便于模板复用），默认 true。</summary>
    public bool Visible { get; set; } = true;

    /// <summary>把元素绘制到毫米坐标系的画布上（由渲染引擎调用）。</summary>
    /// <param name="graphics">已设置 <c>GraphicsUnit.Millimeter</c> 的画布。</param>
    /// <param name="data">字段绑定数据（键不区分大小写），可空。</param>
    public abstract void Draw(System.Drawing.Graphics graphics, IReadOnlyDictionary<string, string?>? data);
}
}
