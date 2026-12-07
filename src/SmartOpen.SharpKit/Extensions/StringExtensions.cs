namespace SmartOpen.SharpKit.Extensions;

/// <summary>字符串常用扩展：安全转换、防空、截断。</summary>
public static class StringExtensions
{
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

        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        suffix ??= string.Empty;

        if (value.Length <= maxLength)
            return value;

        var suffixLength = Math.Min(suffix.Length, maxLength);
        return string.Concat(value.AsSpan(0, maxLength - suffixLength), suffix.AsSpan(0, suffixLength));
    }

    /// <summary>安全截取子串，越界时返回可用部分或空串，不抛异常。</summary>
    public static string SafeSubstring(this string? value, int startIndex, int length)
    {
        if (value is null || length <= 0 || startIndex >= value.Length)
            return string.Empty;

        if (startIndex < 0)
            startIndex = 0;

        return value.Substring(startIndex, Math.Min(length, value.Length - startIndex));
    }

    /// <summary>忽略大小写解析枚举，失败时返回默认值。</summary>
    public static TEnum? ToEnum<TEnum>(this string? value, TEnum? defaultValue = null)
        where TEnum : struct, Enum
        => Enum.TryParse(value, ignoreCase: true, out TEnum result) ? result : defaultValue;
}
