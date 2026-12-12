using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace KaiWu.Toolkit.Json
{
/// <summary>
/// JSON 常用扩展方法（与 <see cref="JsonHelper"/> 同一套默认约定，包装其 Try/安全语义）：
/// <c>obj.ToJson()</c>、<c>json.FromJson&lt;T&gt;()</c>、<c>items.ToJsonList()</c>、<c>json.ToListFromJson&lt;T&gt;()</c> 等。
/// </summary>
/// <remarks>线程安全：纯静态扩展方法，全部方法可多线程并发调用。</remarks>
public static class JsonExtensions
{
    /// <summary>序列化为 JSON 字符串；null 返回 null；失败（循环引用/不支持类型）抛异常，安全版用 <see cref="TryToJson"/>。</summary>
    public static string? ToJson(this object? value, bool indented = false)
        => JsonHelper.ToJson(value, indented);

    /// <summary>安全序列化扩展：任何失败（循环引用、不支持类型等）返回 false 且 json 为 null，不抛异常。</summary>
    public static bool TryToJson(this object? value, out string? json, bool indented = false)
        => JsonHelper.TryToJson(value, out json, indented);

    /// <summary>严格解析扩展：空白或失败直接抛异常（Parse 风格，安全版用 <see cref="FromJson{T}(string?,T)"/>）。</summary>
    [return: MaybeNull]
    public static T ParseJson<T>(this string json)
        => JsonHelper.ParseJson<T>(json);

    /// <summary>JSON 字符串转对象；空白或失败返回 <paramref name="defaultValue"/>，不抛异常。</summary>
    [return: MaybeNull]
    public static T FromJson<T>(this string? json, [MaybeNull] T defaultValue = default!)
        => JsonHelper.FromJson(json, defaultValue);

    /// <summary>Try 版反序列化；空白/失败返回 false。</summary>
    public static bool TryFromJson<T>(this string? json, [MaybeNull] out T value)
        => JsonHelper.TryFromJson(json, out value);

    /// <summary>集合转 JSON 数组；null 集合输出 <c>[]</c>。</summary>
    public static string ToJsonList<T>(this IEnumerable<T>? items, bool indented = false)
        => JsonHelper.ListToJson(items, indented);

    /// <summary>JSON 数组转 <see cref="List{T}"/>；空白、非法 JSON 或元素不匹配时返回空列表，不抛异常。</summary>
    public static List<T> ToListFromJson<T>(this string? json)
        => JsonHelper.JsonToList<T>(json);

    /// <summary><c>{"key": value}</c> 转字典；空白、非法 JSON 或值不匹配时返回空字典，不抛异常。</summary>
    public static Dictionary<string, TValue> ToDictionaryFromJson<TValue>(this string? json)
        => JsonHelper.JsonToDictionary<TValue>(json);

    /// <summary>校验当前字符串是否为合法 JSON。</summary>
    public static bool IsValidJson(this string? json)
        => JsonHelper.IsValidJson(json);

    /// <summary>JSON 字符串转通用对象 <see cref="JsonElement"/>（可按需取值/遍历）；空白或失败返回 null。</summary>
    public static JsonElement? ToJsonElement(this string? json)
        => JsonHelper.ToJsonElement(json);
}
}
