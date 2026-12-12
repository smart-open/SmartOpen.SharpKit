using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KaiWu.Toolkit.Json
{
/// <summary>
/// 自定义转换器便捷基类（配合 [JsonConverter(typeof(X))] 注解使用）：只需实现
/// <see cref="WriteValue"/>（序列化）与 <see cref="TryReadValue"/>（反序列化）两个纯值转换方法，
/// 无需接触 Utf8JsonWriter/Utf8JsonReader，双向天然对称。
/// </summary>
/// <remarks>
/// WriteValue 返回对象可为基础类型/元组/匿名对象/集合（内部经 JsonSerializer 按运行时类型输出；返回 null 输出 JSON null）；
/// TryReadValue 收到整个 JSON 值（<see cref="JsonElement"/>），返回 false 视为解析失败（抛 <see cref="JsonException"/>，Try 语义照常收敛为默认值）。
/// <paramref name="element"/> 仅在 TryReadValue 调用期间有效（复用底层文档，不做深拷贝），调用返回后不得再访问。
/// <para>线程安全：转换器实例会被 System.Text.Json 并发复用，<see cref="WriteValue"/>/<see cref="TryReadValue"/>
/// 必须无状态或自行保证线程安全。</para>
/// <para>**WriteValue 不得返回会再次路由到本转换器的同类型值**（如恒等实现直接返回 T 自身）——那会无限递归导致栈溢出；
/// 返回基础类型/元组/匿名对象/集合等"更底层"的形态。</para>
/// </remarks>
/// <typeparam name="T">目标类型。</typeparam>
public abstract class SimpleJsonConverter<T> : JsonConverter<T>
{
    public sealed override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var json = WriteValue(value);
        if (json is null)
        {
            writer.WriteNullValue();
            return;
        }
        JsonSerializer.Serialize(writer, json, json.GetType(), options);
    }

    [return: MaybeNull]
    public sealed override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            throw new JsonException($"JSON null 无法转换为 {typeof(T).Name}。");

        using (var doc = JsonDocument.ParseValue(ref reader))
        {
            // 直接传 RootElement（元素在 using 块内同步消费完毕，无需 Clone 深拷贝）
            if (!TryReadValue(doc.RootElement, out var value))
                throw new JsonException($"无法将 JSON 值解析为 {typeof(T).Name}。");
            return value;
        }
    }

    /// <summary>序列化：T → JSON 原生值（基础类型/元组/匿名对象/集合均可；返回 null 输出 JSON null）。</summary>
    protected abstract object? WriteValue(T value);

    /// <summary>反序列化：JSON 值 → T；无法解析返回 false（value 可不赋值）。</summary>
    protected abstract bool TryReadValue(JsonElement element, [MaybeNull] out T value);
}
}
