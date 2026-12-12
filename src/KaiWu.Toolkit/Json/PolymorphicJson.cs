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
/// 多态判别键名（可选）：标注在基类/接口上，自定义判别键名，默认 <c>"$type"</c>。
/// 与 <see cref="JsonSubTypeAttribute"/> 配合使用；判别键名与成员名冲突时判别键优先。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = false, Inherited = false)]
public sealed class JsonDiscriminatorAttribute : Attribute
{
    /// <summary>按指定判别键名启用多态。</summary>
    public JsonDiscriminatorAttribute(string typeKey)
    {
        if (string.IsNullOrEmpty(typeKey)) throw new ArgumentException("判别键名不能为空。", nameof(typeKey));
        TypeKey = typeKey;
    }

    /// <summary>判别键名（JSON 中的属性名）。</summary>
    public string TypeKey { get; }
}

/// <summary>
/// 子类映射（可重复）：判别值 → 子类型。标注在启用多态的基类/接口上（子类无需再标注）。
/// 序列化时按对象运行时类型写入判别键；反序列化时按判别值实例化对应子类，
/// 子类成员（含继承的父类属性/字段）全部经反射读写，不重入整体序列化，避免继承链导致的栈溢出。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = true, Inherited = false)]
public sealed class JsonSubTypeAttribute : Attribute
{
    /// <summary>注册一个子类型映射。</summary>
    /// <param name="subType">子类型（须有公共无参构造）。</param>
    /// <param name="discriminator">判别值（JSON 中判别键的取值，不能为空）。</param>
    public JsonSubTypeAttribute(Type subType, string discriminator)
    {
        if (subType is null) throw new ArgumentNullException(nameof(subType));
        if (string.IsNullOrEmpty(discriminator)) throw new ArgumentException("判别值不能为空。", nameof(discriminator));
        SubType = subType;
        Discriminator = discriminator;
    }

    /// <summary>子类型。</summary>
    public Type SubType { get; }

    /// <summary>判别值。</summary>
    public string Discriminator { get; }
}

/// <summary>
/// 多态转换器工厂：对标注了 <see cref="JsonSubTypeAttribute"/> 的类型（含其子类，经基类链回溯）自动生效。
/// 已由 <see cref="JsonHelper"/> 默认 options 注册；自定义 options 时请手动加入 <c>Converters</c>。
/// 注意：若同一类型同时标注了原生 System.Text.Json.Serialization.JsonConverterAttribute（[JsonConverter]），则原生注解优先（STJ 解析顺序）。
/// 限制：多态成员名不应用 <see cref="JsonSerializerOptions.PropertyNamingPolicy"/>（固定按 CLR 名/[JsonPropertyName] 别名输出），
/// 与同一 options 下普通类型可能形态不一致；需要统一命名风格时请勿混用 NamingPolicy 与多态类型。
/// </summary>
public sealed class PolymorphicJsonConverterFactory : JsonConverterFactory
{
    /// <summary>全局单例（内部按目标类型缓存转换器，线程安全）。</summary>
    public static PolymorphicJsonConverterFactory Instance { get; } = new PolymorphicJsonConverterFactory();

    private PolymorphicJsonConverterFactory() { }

    private static readonly ConcurrentDictionary<Type, JsonConverter> ConverterCache = new ConcurrentDictionary<Type, JsonConverter>();

    /// <summary>
    /// 类型自身（或其基类链/接口标注）含 <see cref="JsonSubTypeAttribute"/> 才接管；
    /// 但类型级 [JsonConverter] 注解的类型**不接管**——STJ 解析顺序中 options.Converters 先于类型注解，
    /// 若工厂抢先认领会与注解转换器互相重入（栈溢出），必须让注解优先。
    /// </summary>
    public override bool CanConvert(Type typeToConvert)
    {
        if (typeToConvert.IsPrimitive || typeToConvert.IsValueType
            || typeToConvert == typeof(string) || typeToConvert == typeof(object))
            return false;

        if (typeToConvert.IsDefined(typeof(JsonConverterAttribute), inherit: false))
            return false;

        return FindAnnotatedType(typeToConvert) != null;
    }

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => ConverterCache.GetOrAdd(typeToConvert, t => (JsonConverter)Activator.CreateInstance(
            typeof(PolymorphicJsonConverter<>).MakeGenericType(t)));

    /// <summary>
    /// 回溯找 <see cref="JsonSubTypeAttribute"/> 标注所在类型：先沿基类链（Inherited=false，逐级显式回溯），
    /// 再查类型实现的接口（实现类自身无标注时由标注接口接管，接口多态）。
    /// </summary>
    internal static Type? FindAnnotatedType(Type type)
    {
        for (var current = type; current != null && current != typeof(object); current = current.BaseType)
        {
            if (current.IsDefined(typeof(JsonSubTypeAttribute), inherit: false))
                return current;
        }

        foreach (var iface in type.GetInterfaces())
        {
            if (iface.IsDefined(typeof(JsonSubTypeAttribute), inherit: false))
                return iface;
        }

        return null;
    }
}

/// <summary>
/// 多态转换器（单个声明类型）：判别键 + 反射成员读写。
/// <b>栈溢出防护</b>：序列化时枚举运行时类型的公共属性/字段逐个写出（继承属性天然包含），
/// 反序列化时按判别值实例化子类后逐成员反射赋值——全程不携带运行时整体类型重入序列化器；
/// 即便存在循环引用，也由 STJ 的 64 层深度上限抛 <see cref="JsonException"/> 兜底，而非崩溃。
/// </summary>
/// <typeparam name="T">声明类型（基类/接口/子类均可）。</typeparam>
public sealed class PolymorphicJsonConverter<T> : JsonConverter<T>
{
    private readonly PolymorphicConfig _config;

    public PolymorphicJsonConverter()
    {
        var annotated = PolymorphicJsonConverterFactory.FindAnnotatedType(typeof(T))
            ?? throw new JsonException($"类型 {typeof(T).Name} 及其基类均未标注 JsonSubTypeAttribute，无法启用多态转换。");
        _config = PolymorphicConfig.GetOrBuild(annotated);
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var runtimeType = value!.GetType();
        if (HasCustomConverter(runtimeType))
        {
            // 子类型标注了 [JsonConverter]：序列化形态全权交给该转换器（含判别键，须自行写出）
            JsonSerializer.Serialize(writer, value, runtimeType, options); // 属性级注解优先于 options，不会重入本转换器
            return;
        }

        if (!_config.DiscriminatorByType.TryGetValue(runtimeType, out var discriminator))
            throw new JsonException($"运行时类型 {runtimeType.Name} 未通过 JsonSubTypeAttribute 注册，无法确定判别值。");

        writer.WriteStartObject();
        writer.WriteString(_config.TypeKey, discriminator);

        foreach (var member in MemberAccessor.GetMembers(runtimeType))
        {
            // 判别键优先（忽略大小写，与读侧跳过口径一致，避免写读不对称导致成员数据静默丢失）
            if (string.Equals(member.JsonName, _config.TypeKey, StringComparison.OrdinalIgnoreCase))
                continue;
            writer.WritePropertyName(member.JsonName);
            JsonSerializer.Serialize(writer, member.Getter(value), member.MemberType, options);
        }
        writer.WriteEndObject();
    }

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"多态类型 {typeof(T).Name} 期望 JSON 对象，实际遇到 {reader.TokenType}。");

        using (var doc = JsonDocument.ParseValue(ref reader))
        {
            var root = doc.RootElement;
            string? discriminator = null;
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, _config.TypeKey, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                        throw new JsonException($"判别键 \"{_config.TypeKey}\" 的值必须为字符串，实际为 {property.Value.ValueKind}。");
                    discriminator = property.Value.GetString();
                    break;
                }
            }

            Type targetType;
            if (discriminator != null)
            {
                if (!_config.SubTypeByDiscriminator.TryGetValue(discriminator, out targetType)
                    || !typeof(T).IsAssignableFrom(targetType))
                    throw new JsonException($"判别值 \"{discriminator}\" 未注册或不是 {typeof(T).Name} 的子类型。");
            }
            else if (!typeof(T).IsAbstract && !typeof(T).IsInterface)
            {
                targetType = typeof(T); // 无判别键且声明类型可实例化：按声明类型反射填充（不重入 STJ）
            }
            else
            {
                throw new JsonException($"缺少判别键 \"{_config.TypeKey}\"，无法确定 {typeof(T).Name} 的具体子类型。");
            }

            if (targetType != typeof(T) && HasCustomConverter(targetType))
            {
                // 子类型标注了 [JsonConverter]：整个对象（含判别键）委托该转换器整体反序列化
                //（STJ 的 JsonElement 重载内部会 GetRawText 重解析一次，成本与显式 GetRawText 相当，此处胜在意图清晰）
                var converted = JsonSerializer.Deserialize(root, targetType, options);
                return (T)converted!;
            }

            var target = CreateInstance(targetType);
            var members = MemberAccessor.GetMembers(targetType);
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, _config.TypeKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                var member = MatchMember(members, property.Name, options);
                if (member == null || member.Setter == null)
                    continue; // 未知键或只读成员忽略
                member.Setter(target, property.Value.Deserialize(member.MemberType, options));
            }
            return (T)target;
        }
    }

    /// <summary>类型是否标注了原生 [JsonConverter]（注解子类的序列化/反序列化全权交给该转换器）。</summary>
    private static bool HasCustomConverter(Type type)
        => type.IsDefined(typeof(JsonConverterAttribute), inherit: false);

    /// <summary>成员匹配：先精确匹配（含 JsonPropertyName 别名），开 PropertyNameCaseInsensitive 时再忽略大小写兜底。</summary>
    private static MemberAccessor? MatchMember(List<MemberAccessor> members, string jsonName, JsonSerializerOptions options)
    {
        foreach (var m in members)
            if (string.Equals(m.JsonName, jsonName, StringComparison.Ordinal))
                return m;

        if (options.PropertyNameCaseInsensitive)
        {
            foreach (var m in members)
                if (string.Equals(m.JsonName, jsonName, StringComparison.OrdinalIgnoreCase))
                    return m;
        }
        return null;
    }

    private static object CreateInstance(Type targetType)
    {
        try
        {
            return Activator.CreateInstance(targetType);
        }
        catch (Exception ex)
        {
            throw new JsonException($"多态子类型 {targetType.Name} 缺少公共无参构造，无法实例化。", ex);
        }
    }
}

/// <summary>多态映射配置（按标注类型缓存）。</summary>
internal sealed class PolymorphicConfig
{
    private static readonly ConcurrentDictionary<Type, PolymorphicConfig> Cache = new ConcurrentDictionary<Type, PolymorphicConfig>();

    /// <summary>判别键名（默认 "$type"）。</summary>
    public string TypeKey { get; private set; } = "$type";

    /// <summary>判别值 → 子类型。</summary>
    public Dictionary<string, Type> SubTypeByDiscriminator { get; private set; } = new Dictionary<string, Type>(StringComparer.Ordinal);

    /// <summary>运行时类型 → 判别值。</summary>
    public Dictionary<Type, string> DiscriminatorByType { get; private set; } = new Dictionary<Type, string>();

    public static PolymorphicConfig GetOrBuild(Type annotatedType)
        => Cache.GetOrAdd(annotatedType, t =>
        {
            var config = new PolymorphicConfig { TypeKey = t.GetCustomAttribute<JsonDiscriminatorAttribute>(inherit: false)?.TypeKey ?? "$type" };
            foreach (var attr in t.GetCustomAttributes<JsonSubTypeAttribute>(inherit: false))
            {
                if (config.SubTypeByDiscriminator.ContainsKey(attr.Discriminator))
                    throw new JsonException($"判别值 \"{attr.Discriminator}\" 在 {t.Name} 上重复注册。");
                if (config.DiscriminatorByType.ContainsKey(attr.SubType))
                    throw new JsonException($"子类型 {attr.SubType.Name} 在 {t.Name} 上重复注册了多个判别值（写读不对称，不予支持）。");
                config.SubTypeByDiscriminator[attr.Discriminator] = attr.SubType;
                config.DiscriminatorByType[attr.SubType] = attr.Discriminator;
            }
            return config;
        });
}

/// <summary>
/// 成员访问器（反射派生，按具体类型缓存）：公共实例属性（可读；可写才参与反序列化）与公共实例字段，
/// 含继承自基类的成员；遵循 <see cref="JsonPropertyNameAttribute"/> 别名与 <see cref="JsonIgnoreAttribute"/> 跳过。
/// </summary>
internal sealed class MemberAccessor
{
    private static readonly ConcurrentDictionary<Type, List<MemberAccessor>> Cache = new ConcurrentDictionary<Type, List<MemberAccessor>>();

    private MemberAccessor(string jsonName, Type memberType, Func<object, object?> getter, Action<object, object?>? setter)
    {
        JsonName = jsonName;
        MemberType = memberType;
        Getter = getter;
        Setter = setter;
    }

    /// <summary>JSON 键名（[JsonPropertyName] 别名优先）。</summary>
    public string JsonName { get; }

    /// <summary>声明成员类型（按此类型反序列化，嵌套多态类型可继续递归解析）。</summary>
    public Type MemberType { get; }

    public Func<object, object?> Getter { get; }

    /// <summary>null = 只读属性/字段，写侧正常输出、读侧跳过。</summary>
    public Action<object, object?>? Setter { get; }

    public static List<MemberAccessor> GetMembers(Type concreteType)
        => Cache.GetOrAdd(concreteType, t =>
        {
            var result = new List<MemberAccessor>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var property in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0
                    || property.GetMethod == null
                    || property.IsDefined(typeof(JsonIgnoreAttribute), inherit: false))
                    continue;

                var name = property.GetCustomAttribute<JsonPropertyNameAttribute>(inherit: false)?.Name ?? property.Name;
                if (!seen.Add(name))
                    continue;

                Action<object, object?>? setter = null;
                if (property.CanWrite && property.GetSetMethod(nonPublic: false) != null)
                    setter = (o, v) => property.SetValue(o, v);

                result.Add(new MemberAccessor(name, property.PropertyType, o => property.GetValue(o), setter));
            }

            foreach (var field in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.IsInitOnly // readonly 字段写回不可靠，读侧跳过（写侧仍输出）
                    || field.IsDefined(typeof(JsonIgnoreAttribute), inherit: false))
                    continue;

                var name = field.GetCustomAttribute<JsonPropertyNameAttribute>(inherit: false)?.Name ?? field.Name;
                if (!seen.Add(name))
                    continue; // 与属性同名（如自动属性手写同名字段）时属性优先

                result.Add(new MemberAccessor(name, field.FieldType, o => field.GetValue(o), (o, v) => field.SetValue(o, v)));
            }

            return result;
        });
}
}
