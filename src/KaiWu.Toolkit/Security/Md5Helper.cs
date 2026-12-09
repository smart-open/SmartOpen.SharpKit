using System;
using System.Text;
using System.Security.Cryptography;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Security
{
/// <summary>
/// MD5 摘要（128 位，仅用于完整性校验，不用于密码存储）。
/// 摘要类统一 API：<see cref="ComputeHex"/> / <see cref="ComputeHash"/> / <see cref="Verify"/>（固定时间比较）。
/// </summary>
public static class Md5Helper
{
    /// <summary>计算字符串（UTF-8）的 MD5 摘要，返回小写十六进制。</summary>
    public static string ComputeHex(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return ComputeHex(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>计算字节数组的 MD5 摘要，返回小写十六进制。</summary>
    public static string ComputeHex(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return CryptoCompat.ToHexLower(ComputeHash(data));
    }

    /// <summary>计算字符串（UTF-8）的 MD5 摘要。</summary>
    public static byte[] ComputeHash(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return ComputeHash(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>计算字节数组的 MD5 摘要。</summary>
    public static byte[] ComputeHash(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return CryptoCompat.Md5(data);
    }

    /// <summary>校验摘要是否匹配（固定时间比较；expectedHex 忽略大小写，非法十六进制串返回 false）。</summary>
    public static bool Verify(string text, string expectedHex)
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

        return CryptoCompat.FixedTimeEquals(ComputeHash(text), expected);
    }
}
}
