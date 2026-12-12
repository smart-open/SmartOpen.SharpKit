using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace KaiWu.Toolkit.Json
{
/// <summary>
/// JSON 处理辅助：对象（普通对象/匿名对象/集合/字典/基础类型/元组/公共字段）与 JSON 字符串互转。
/// 基于 System.Text.Json，默认约定：
/// - 公共字段参与序列化/反序列化（<c>IncludeFields</c>），属性名忽略大小写匹配；
/// - 中文等非 ASCII 字符原样输出不转义（<c>UnsafeRelaxedJsonEscaping</c>，仅适用于 UTF-8 文本/文件等非 HTML 场景）；
/// - ValueTuple 按 JSON 数组形态 <c>[item1, item2, ...]</c> 转换（见 <see cref="ValueTupleJsonConverterFactory"/>）；
/// - 多态：基类/接口标注 <see cref="JsonSubTypeAttribute"/> 后按判别值（默认键 "$type"，可经
///   <see cref="JsonDiscriminatorAttribute"/> 自定义）序列化/实例化对应子类，子类成员经反射读写不重入；
/// - 原生 <see cref="System.Text.Json.Serialization.JsonConverterAttribute"/>（[JsonConverter]）注解照常生效（优先级高于 options 注册的转换器）；
/// - <c>FromXxx</c>/<c>Try</c> 系列不抛异常（Try 语义），<c>ParseJson&lt;T&gt;</c> 失败才抛 <see cref="JsonException"/>。
/// </summary>
/// <remarks>线程安全：本类为纯静态工具，内部序列化选项创建后冻结只读，全部方法可多线程并发调用。</remarks>
public static class JsonHelper
{
    private static readonly JsonSerializerOptions CompactOptions = CreateOptions(indented: false);
    private static readonly JsonSerializerOptions IndentedOptions = CreateOptions(indented: true);

    /// <summary>按库默认约定创建序列化选项；自定义 options 时建议基于此方法并在 <c>Converters</c> 中加入元组转换器。</summary>
    public static JsonSerializerOptions CreateOptions(bool indented = false)
    {
        return new JsonSerializerOptions
        {
            WriteIndented = indented,
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }.WithToolkitConverters();
    }

    // ---------- 序列化：对象 → JSON ----------

    /// <summary>序列化为 JSON 字符串；value 为 null 返回 null；失败（循环引用/不支持类型等）抛异常，安全版见 <see cref="TryToJson"/>。</summary>
    public static string? ToJson(object? value, bool indented = false)
        => value is null
            ? null
            : JsonSerializer.Serialize(value, value.GetType(), indented ? IndentedOptions : CompactOptions);

    /// <summary>安全序列化：任何失败（循环引用、不支持类型等）返回 false 且 json 为 null，不抛异常。</summary>
    public static bool TryToJson(object? value, out string? json, bool indented = false)
    {
        try
        {
            json = ToJson(value, indented);
            return true;
        }
        catch (Exception)
        {
            json = null;
            return false;
        }
    }

    /// <summary>集合转 JSON 数组；items 为 null 时输出 <c>[]</c>（元素可为集合/元组/基础类型任意组合）。</summary>
    public static string ListToJson<T>(IEnumerable<T>? items, bool indented = false)
        => JsonSerializer.Serialize(items ?? (IEnumerable<T>)Array.Empty<T>(), indented ? IndentedOptions : CompactOptions);

    // ---------- 反序列化：JSON → 对象 ----------

    /// <summary>JSON 字符串转对象（基础类型/对象/元组/集合均可）；空白或失败时返回 <paramref name="defaultValue"/>，不抛异常。</summary>
    [return: MaybeNull]
    public static T FromJson<T>(string? json, [MaybeNull] T defaultValue = default!)
    {
        if (string.IsNullOrWhiteSpace(json))
            return defaultValue;

        try
        {
            var result = JsonSerializer.Deserialize<T>(json!, CompactOptions); // C# 8 流分析无法从 IsNullOrWhiteSpace 传播非空
            return result is null ? defaultValue : result;
        }
        catch (Exception)
        {
            return defaultValue;
        }
    }

    /// <summary>Try 版反序列化：成功返回 true 并输出结果；空白/失败返回 false（不抛异常）。</summary>
    public static bool TryFromJson<T>(string? json, [MaybeNull] out T value)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            value = default;
            return false;
        }

        try
        {
            value = JsonSerializer.Deserialize<T>(json!, CompactOptions); // 同上，IsNullOrWhiteSpace 不传播非空
            return value != null;
        }
        catch (Exception)
        {
            value = default;
            return false;
        }
    }

    /// <summary>严格解析：空白或失败直接抛异常（Parse 风格，安全版见 <see cref="FromJson{T}(string, T)"/>）；
    /// JSON 字面量 "null" 对引用类型合法返回 null。</summary>
    [return: MaybeNull]
    public static T ParseJson<T>(string json)
        => JsonSerializer.Deserialize<T>(json, CompactOptions);

    /// <summary>JSON 数组转 <see cref="List{T}"/>；空白、非法 JSON 或元素不匹配时返回空列表，不抛异常。</summary>
    public static List<T> JsonToList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new List<T>();

        try
        {
            var result = JsonSerializer.Deserialize<List<T>>(json!, CompactOptions);
            return result ?? new List<T>();
        }
        catch (Exception)
        {
            return new List<T>();
        }
    }

    /// <summary>Try 版数组转换：成功返回 true 并输出列表；空白/失败返回 false。</summary>
    public static bool TryJsonToList<T>(string? json, out List<T> items)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            items = new List<T>();
            return false;
        }

        try
        {
            var result = JsonSerializer.Deserialize<List<T>>(json!, CompactOptions);
            if (result is null)
            {
                items = new List<T>();
                return false;
            }
            items = result;
            return true;
        }
        catch (Exception)
        {
            items = new List<T>();
            return false;
        }
    }

    /// <summary>
    /// <c>{"key": value}</c> 形式的 JSON 转字典（值类型任意）；空白、非法 JSON 或值不匹配时返回空字典，不抛异常。
    /// JSON 中的 null 值原样落入字典（引用类型为 null）；值类型（如 int）遇 null 元素则整体失败返回空字典。
    /// 注意：JSON 对象的键恒为字符串，非字符串键场景请用 <see cref="FromJson{T}(string, T)"/> 配合自定义键类型。
    /// </summary>
    public static Dictionary<string, TValue> JsonToDictionary<TValue>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, TValue>();

        try
        {
            var result = JsonSerializer.Deserialize<Dictionary<string, TValue>>(json!, CompactOptions);
            return result ?? new Dictionary<string, TValue>();
        }
        catch (Exception)
        {
            return new Dictionary<string, TValue>();
        }
    }

    /// <summary>校验字符串是否为合法 JSON（对象/数组/基础值均可）；空白或解析失败返回 false。</summary>
    public static bool IsValidJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using (JsonDocument.Parse(json!))
                return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>JSON 字符串转通用对象 <see cref="JsonElement"/>（后续可按需取值/遍历）；空白或失败返回 null，不抛异常。</summary>
    public static JsonElement? ToJsonElement(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using (var doc = JsonDocument.Parse(json!))
            {
                return doc.RootElement.Clone();
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 说明：Try 系列方法 catch (Exception) 兜底而非只筛 JsonException——
    // STJ 对转换器内部/属性 getter 抛出的任意异常不包装、原样穿透（如懒加载 getter 抛 NRE），
    // 若只筛 JsonException 会破坏 Try 语义；StackOverflowException/OOM 类致命异常本身不可捕获，不在收敛范围。
}
}
