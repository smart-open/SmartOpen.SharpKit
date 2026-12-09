using System;
using System.Text;
using System.Security.Cryptography;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Security
{
/// <summary>SHA 摘要算法版本（顶级枚举）。</summary>
public enum ShaVersion
{
    Sha1,
    Sha256,
    Sha384,
    Sha512
}

/// <summary>
/// SHA 家族摘要算法（SHA-1/256/384/512）与 HMAC-SHA256。
/// 摘要类统一 API：<see cref="ComputeHex"/> / <see cref="ComputeHash"/> / <see cref="Verify"/>（固定时间比较）。
/// </summary>
public static class ShaHelper
{
    /// <summary>计算字符串（UTF-8）的 SHA 摘要，返回小写十六进制。默认 SHA-256。</summary>
    public static string ComputeHex(string text, ShaVersion version = ShaVersion.Sha256)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return ComputeHex(Encoding.UTF8.GetBytes(text), version);
    }

    /// <summary>计算字节数组的 SHA 摘要，返回小写十六进制。默认 SHA-256。</summary>
    public static string ComputeHex(byte[] data, ShaVersion version = ShaVersion.Sha256)
        => CryptoCompat.ToHexLower(ComputeHash(data, version));

    /// <summary>计算字符串（UTF-8）的 SHA 摘要。默认 SHA-256。</summary>
    public static byte[] ComputeHash(string text, ShaVersion version = ShaVersion.Sha256)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return ComputeHash(Encoding.UTF8.GetBytes(text), version);
    }

    /// <summary>计算字节数组的 SHA 摘要。默认 SHA-256。</summary>
    public static byte[] ComputeHash(byte[] data, ShaVersion version = ShaVersion.Sha256)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return version switch
        {
            ShaVersion.Sha1 => CryptoCompat.Sha1(data),
            ShaVersion.Sha256 => CryptoCompat.Sha256(data),
            ShaVersion.Sha384 => CryptoCompat.Sha384(data),
            ShaVersion.Sha512 => CryptoCompat.Sha512(data),
            _ => throw new ArgumentOutOfRangeException(nameof(version), version, null)
        };
    }

    /// <summary>校验摘要是否匹配（固定时间比较；expectedHex 忽略大小写，非法十六进制串返回 false）。默认 SHA-256。</summary>
    public static bool Verify(string text, string expectedHex, ShaVersion version = ShaVersion.Sha256)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        if (string.IsNullOrWhiteSpace(expectedHex))
            return false;

        byte[] expected;
        try
        {
            expected = CryptoCompat.FromHex(expectedHex);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptoCompat.FixedTimeEquals(ComputeHash(text, version), expected);
    }

    /// <summary>计算 HMAC-SHA256（密钥与数据均为 UTF-8），返回小写十六进制。</summary>
    public static string HmacSha256Hex(string data, string key)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (key is null) throw new ArgumentNullException(nameof(key));

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        return CryptoCompat.ToHexLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(data)));
    }
}
}
