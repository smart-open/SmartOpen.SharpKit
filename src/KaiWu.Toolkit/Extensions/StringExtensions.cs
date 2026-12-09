using System;
using System.Linq;
using System.Text.RegularExpressions;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Extensions
{
/// <summary>字符串常用扩展：安全转换、防空、截断、编码校验。</summary>
public static class StringExtensions
{
    private static readonly Regex DigitCodeRegex = new Regex("^[0-9]+$", RegexOptions.Compiled); // 显式 ASCII 数字，拒绝全角/其他 Unicode 数字

    /// <summary>解析整数，失败时返回默认值。</summary>
    public static int ToIntOrDefault(this string? value, int defaultValue = 0)
        => int.TryParse(value, out var result) ? result : defaultValue;

    public static bool IsNullOrEmpty(this string? value) => string.IsNullOrEmpty(value);

    public static bool IsNullOrWhiteSpace(this string? value) => string.IsNullOrWhiteSpace(value);

    /// <summary>超长截断并以 <paramref name="suffix"/> 结尾；suffix 为 null 时视为空串。</summary>
    public static string? Truncate(this string? value, int maxLength, string? suffix = "...")
    {
        if (value is null)
            return null;

        if (maxLength < 0)
            throw new ArgumentOutOfRangeException(nameof(maxLength));
        suffix ??= string.Empty;

        if (value.Length <= maxLength)
            return value;

        var suffixLength = Math.Min(suffix.Length, maxLength);
        var cut = maxLength - suffixLength;
        // 截断点落在 UTF-16 代理对中间时回退 1 个 char，避免产生孤立代理项（后续 UTF8 编码变 U+FFFD 乱码）
        if (cut > 0 && cut < value.Length && char.IsHighSurrogate(value[cut - 1]))
            cut--;
        return value.Substring(0, cut) + suffix.Substring(0, suffixLength);
    }

    /// <summary>安全截取子串，越界时返回可用部分或空串，不抛异常。</summary>
    public static string SafeSubstring(this string? value, int startIndex, int length)
    {
        if (value is null || length <= 0 || startIndex >= value.Length)
            return string.Empty;

        if (startIndex < 0)
            startIndex = 0;

        // 起点落在代理对中间（低代理上）→ 跳过孤立低代理
        if (startIndex < value.Length && char.IsLowSurrogate(value[startIndex]))
            startIndex++;

        var count = Math.Min(length, value.Length - startIndex);
        // 截断点落在代理对中间（末字符是高代理）→ 少取 1 个 char
        if (count > 0 && startIndex + count < value.Length && char.IsHighSurrogate(value[startIndex + count - 1]))
            count--;
        return value.Substring(startIndex, count);
    }

    /// <summary>忽略大小写解析枚举（接受已定义成员与 Flags 组合名，拒绝未定义数字值），失败时返回默认值。</summary>
    public static TEnum? ToEnum<TEnum>(this string? value, TEnum? defaultValue = null)
        where TEnum : struct, Enum
        => Enum.TryParse(value, ignoreCase: true, out TEnum result) && EnumHelper.IsValidValue(result)
            ? result
            : defaultValue;

    /// <summary>校验是否为指定长度的纯数字编码（如条码、编号）。</summary>
    public static bool IsDigitCode(this string? code, int length)
        => !string.IsNullOrWhiteSpace(code)
           && length > 0
           && code!.Length == length // C# 8 流分析无法从 IsNullOrWhiteSpace 传播非空
           && DigitCodeRegex.IsMatch(code);
}
}
