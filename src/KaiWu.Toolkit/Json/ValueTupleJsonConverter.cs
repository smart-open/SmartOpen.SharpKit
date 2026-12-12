using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KaiWu.Toolkit.Json
{
/// <summary>
/// ValueTuple 转换器工厂：把 <c>(T1, T2, ...)</c> 元组与 JSON 数组 <c>[item1, item2, ...]</c> 互转（1~8 元及任意嵌套）。
/// System.Text.Json 默认把元组的公共字段 Item1... 当普通字段按对象输出，且读取侧字段匹配易错；
/// 这里统一为"数组形态"，跨语言解析更友好。经 <see cref="JsonConverterAttribute"/> 无法自动发现，
/// 由 <see cref="JsonHelper"/> 的默认选项注册，用户自定义 options 时请手动加入 <c>Converters</c>。
/// </summary>
public sealed class ValueTupleJsonConverterFactory : JsonConverterFactory
{
    /// <summary>全局单例（内部转换器按元组类型缓存，线程安全）。</summary>
    public static ValueTupleJsonConverterFactory Instance { get; } = new ValueTupleJsonConverterFactory();

    private ValueTupleJsonConverterFactory() { }

    private static readonly ConcurrentDictionary<Type, JsonConverter> ConverterCache = new ConcurrentDictionary<Type, JsonConverter>();

    /// <summary>
    /// 只认 1~8 元泛型 ValueTuple（注意各元数是不同的泛型类型 ValueTuple`1...ValueTuple`8，不能只比 typeof(ValueTuple&lt;&gt;)）；
    /// 0 元 <see cref="ValueTuple"/>（极少使用）不支持。
    /// </summary>
    public override bool CanConvert(Type typeToConvert)
    {
        if (!typeToConvert.IsGenericType || !typeToConvert.IsValueType)
            return false;

        var name = typeToConvert.GetGenericTypeDefinition().Name;
        return typeToConvert.GetGenericTypeDefinition().Namespace == "System"
               && name.StartsWith("ValueTuple`", StringComparison.Ordinal)
               && int.TryParse(name.Substring("ValueTuple`".Length), out int arity)
               && arity >= 1 && arity <= 8;
    }

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => ConverterCache.GetOrAdd(typeToConvert, t => (JsonConverter)Activator.CreateInstance(
            typeof(ValueTupleJsonConverter<>).MakeGenericType(t)));
}

/// <summary>单个闭包元组类型的转换器：数组形态读/写，反射访问公共字段 Item1..Item7 与 Rest（8 元及以上按嵌套展开）。</summary>
internal sealed class ValueTupleJsonConverter<TTuple> : JsonConverter<TTuple> where TTuple : struct
{
    // 元组字段集合固定不变：按类型缓存布局（避免每次读写都反射枚举），Rest 字段按名称查找（不依赖 CLI 字段声明顺序）
    private static readonly ConcurrentDictionary<Type, TupleLayout> LayoutCache = new ConcurrentDictionary<Type, TupleLayout>();

    private readonly TupleLayout _layout = GetLayout(typeof(TTuple));

    private static TupleLayout GetLayout(Type tupleType)
        => LayoutCache.GetOrAdd(tupleType, t =>
        {
            var fields = t.GetFields(BindingFlags.Public | BindingFlags.Instance);
            FieldInfo? rest = null;
            foreach (var field in fields)
            {
                if (field.Name == "Rest") { rest = field; break; }
            }
            return new TupleLayout(fields, rest);
        });

    private readonly struct TupleLayout
    {
        public TupleLayout(FieldInfo[] fields, FieldInfo? rest)
        {
            Fields = fields;
            Rest = rest;
        }

        public FieldInfo[] Fields { get; }
        public FieldInfo? Rest { get; }
        public int MainCount => Rest is null ? Fields.Length : Fields.Length - 1;
    }

    public override TTuple Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException($"元组 {typeof(TTuple).Name} 期望 JSON 数组，实际遇到 {reader.TokenType}。");

        using (var doc = JsonDocument.ParseValue(ref reader))
        {
            var items = doc.RootElement.EnumerateArray().ToList();
            int consumed;
            var result = BuildTuple(typeof(TTuple), items, 0, options, out consumed);
            if (consumed != items.Count)
                throw new JsonException($"元组 {typeof(TTuple).Name} 需要 {consumed} 个元素，实际 {items.Count} 个。");
            return (TTuple)result;
        }
    }

    public override void Write(Utf8JsonWriter writer, TTuple value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        object current = value;
        TupleLayout layout = _layout;
        while (true)
        {
            for (int i = 0; i < layout.MainCount; i++)
                JsonSerializer.Serialize(writer, layout.Fields[i].GetValue(current), layout.Fields[i].FieldType, options);

            if (layout.Rest is null)
                break;

            var rest = layout.Rest.GetValue(current); // struct 的 Rest 不可能为 null，防御性判断
            if (rest is null)
                break;
            current = rest;
            layout = GetLayout(rest.GetType());
        }
        writer.WriteEndArray();
    }

    /// <summary>按元组字段声明从数组元素递归构造元组实例；<paramref name="consumed"/> 返回实际消耗的元素个数。</summary>
    private static object BuildTuple(Type tupleType, List<JsonElement> items, int start, JsonSerializerOptions options, out int consumed)
    {
        TupleLayout layout = GetLayout(tupleType);
        if (layout.Fields.Length == 0)
            throw new JsonException($"类型 {tupleType} 不含元组字段，无法按数组构造。");

        var ctorArgs = new object[layout.Fields.Length];

        for (int i = 0; i < layout.MainCount; i++)
        {
            int idx = start + i;
            if (idx >= items.Count)
                throw new JsonException($"元组 {tupleType.Name} 缺少第 {i + 1} 个元素。");
            ctorArgs[i] = items[idx].Deserialize(layout.Fields[i].FieldType, options)!; // 字段类型可空时 null 是合法值，仅标注层面收敛
        }

        if (layout.Rest != null)
        {
            int restIndex = Array.IndexOf(layout.Fields, layout.Rest);
            int restConsumed;
            ctorArgs[restIndex] = BuildTuple(layout.Rest.FieldType, items, start + layout.MainCount, options, out restConsumed);
            consumed = layout.MainCount + restConsumed;
        }
        else
        {
            consumed = layout.Fields.Length;
        }

        return Activator.CreateInstance(tupleType, ctorArgs)!;
    }
}

/// <summary>序列化选项扩展：挂载库内置转换器（元组 + 多态）到自定义 options 上（须在 options 首次使用前调用，冻结后不可再加）。</summary>
internal static class JsonSerializerOptionsToolkitExtensions
{
    public static JsonSerializerOptions WithToolkitConverters(this JsonSerializerOptions options)
    {
        options.Converters.Add(ValueTupleJsonConverterFactory.Instance);
        options.Converters.Add(PolymorphicJsonConverterFactory.Instance);
        return options;
    }
}
}
