using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;

namespace KaiWu.Toolkit.Helpers
{
/// <summary>枚举辅助：Description 特性文本、Flags 拆分与组合。支持含负值成员的枚举。</summary>
public static class EnumHelper
{
    private static readonly ConcurrentDictionary<(Type Type, string Key), string> DescriptionCache = new ConcurrentDictionary<(Type Type, string Key), string>();

    /// <summary>取枚举值的 <see cref="DescriptionAttribute"/> 文本；无特性时返回枚举名。</summary>
    public static string GetDescription<TEnum>(this TEnum value) where TEnum : struct, Enum
        => GetDescription((Enum)(object)value);

    public static string GetDescription(Enum value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        var type = value.GetType();
        var name = value.ToString(); // 已定义值 = 枚举名；未定义组合值 = "Read, Write" 之类

        if (name is null || !Enum.IsDefined(type, name))
            return value.ToString("D"); // 未定义值（含 Flags 组合）→ 数字串（负值枚举同样安全，不走缓存）

        // 已定义值：缓存 (类型, 枚举名) → Description 文本
        return DescriptionCache.GetOrAdd((type, name), k =>
            k.Type.GetField(k.Key)?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? k.Key);
    }

    /// <summary>
    /// 按 Description 文本反解析；找不到时回退按名称解析（忽略大小写）。失败返回 null。
    /// 名称解析到的值必须是**已定义**的枚举成员（拒绝未定义数字，如 "999"）。
    /// </summary>
    public static TEnum? FromDescription<TEnum>(this string? description) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(description))
            return null;

        foreach (var v in GetValues<TEnum>())
        {
            if (string.Equals(GetDescription(v), description, StringComparison.OrdinalIgnoreCase))
                return v;
        }

        return Enum.TryParse<TEnum>(description, ignoreCase: true, out var result)
               && IsValidValue(result)
            ? (TEnum?)result
            : null;
    }

    /// <summary>
    /// 值是否为合法枚举值：已定义成员，或 Flags 组合名（如 "Read, Write"，每个分段均为已定义成员）。
    /// 直接用 Enum.IsDefined 会误杀组合名；纯数字串（"999"）无论单值还是组合都不合法。
    /// </summary>
    public static bool IsValidValue(Enum value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value)); // 与 GetDescription 守卫策略一致
        var text = value.ToString();
        var type = value.GetType();
        if (text.IndexOf(',') < 0)
            return Enum.IsDefined(type, value);

        foreach (var part in text.Split(','))
        {
            if (!Enum.IsDefined(type, part.Trim()))
                return false;
        }
        return true;
    }

    /// <summary>枚举全部值的 (值, 描述) 列表（按枚举数值排序）。</summary>
    public static IReadOnlyList<(TEnum Value, string Description)> GetDescriptions<TEnum>()
        where TEnum : struct, Enum
        => GetValues<TEnum>().Select(v => (v, GetDescription(v))).ToList();

    // 反射缓存：Enum.GetValues + Cast 每次调用 3~10µs；按类型缓存后覆盖 GetDescriptions/FromDescription/SplitFlags
    private static readonly ConcurrentDictionary<Type, Array> ValuesCache = new ConcurrentDictionary<Type, Array>();

    /// <summary>枚举全部值（net48 无 Enum.GetValues&lt;T&gt;() 泛型重载，经非泛型版本转换；结果按类型缓存，返回副本防外部修改缓存）。</summary>
    public static TEnum[] GetValues<TEnum>() where TEnum : struct, Enum
        => (TEnum[])ValuesCache.GetOrAdd(typeof(TEnum), t => Enum.GetValues(t).Cast<TEnum>().ToArray()).Clone();

    /// <summary>拆分 Flags 枚举：返回所有被置位的"单比特"已定义枚举值（跳过 0、组合值如 All）。</summary>
    public static IEnumerable<TEnum> SplitFlags<TEnum>(this TEnum flags) where TEnum : struct, Enum
    {
        var bits = ToBits(flags);
        foreach (var v in GetValues<TEnum>())
        {
            var b = ToBits(v);
            if (b != 0 && (bits & b) == b && (b & (b - 1)) == 0) // 只取单比特定义值
                yield return v;
        }
    }

    /// <summary>合并多个枚举值为 Flags 组合值。</summary>
    public static TEnum CombineFlags<TEnum>(IEnumerable<TEnum> values) where TEnum : struct, Enum
    {
        ulong bits = 0;
        foreach (var v in values)
            bits |= ToBits(v);
        return (TEnum)FromBits(typeof(TEnum), bits);
    }

    /// <summary>设置/清除某个标志位。</summary>
    public static TEnum SetFlag<TEnum>(this TEnum value, TEnum flag, bool on) where TEnum : struct, Enum
        => (TEnum)FromBits(typeof(TEnum), on
            ? ToBits(value) | ToBits(flag)
            : ToBits(value) & ~ToBits(flag));

    /// <summary>枚举值 → 位表示（兼容有符号底层类型的负值成员）。</summary>
    private static ulong ToBits(object value)
    {
        var code = Type.GetTypeCode(Enum.GetUnderlyingType(value.GetType()));
        var signed = code == TypeCode.SByte || code == TypeCode.Int16
            || code == TypeCode.Int32 || code == TypeCode.Int64;
        return signed
            ? unchecked((ulong)Convert.ToInt64(value)) // 负值按二进制补码转为位表示
            : Convert.ToUInt64(value);
    }

    /// <summary>位表示 → 枚举值（兼容有符号底层类型的负值成员）。</summary>
    private static object FromBits(Type enumType, ulong bits)
        => Type.GetTypeCode(Enum.GetUnderlyingType(enumType)) switch
        {
            TypeCode.SByte => Enum.ToObject(enumType, unchecked((sbyte)bits)),
            TypeCode.Int16 => Enum.ToObject(enumType, unchecked((short)bits)),
            TypeCode.Int32 => Enum.ToObject(enumType, unchecked((int)bits)),
            TypeCode.Int64 => Enum.ToObject(enumType, unchecked((long)bits)),
            _ => Enum.ToObject(enumType, bits)
        };
}
}
