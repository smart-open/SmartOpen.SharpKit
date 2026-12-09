using System;
using System.Text;
using System.Security.Cryptography;
using KaiWu.Toolkit.Helpers;
using Org.BouncyCastle.Security;

namespace KaiWu.Toolkit.Security
{
/// <summary>
/// SM3 国密摘要算法（GB/T 32905-2016），输出 256 位（32 字节）。
/// 输出十六进制小写字符串，与 <see cref="Md5Helper"/> 风格一致。
/// </summary>
public static class Sm3Helper
{
    /// <summary>计算字符串（UTF-8）的 SM3 摘要，返回小写十六进制。</summary>
    public static string ComputeHex(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return ComputeHex(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>计算字节数组的 SM3 摘要，返回小写十六进制。</summary>
    public static string ComputeHex(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return CryptoCompat.ToHexLower(ComputeHash(data));
    }

    /// <summary>计算字符串（UTF-8）的 SM3 摘要。</summary>
    public static byte[] ComputeHash(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return ComputeHash(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>计算字节数组的 SM3 摘要。</summary>
    public static byte[] ComputeHash(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        var digest = DigestUtilities.GetDigest("SM3");
        digest.BlockUpdate(data, 0, data.Length);
        var result = new byte[digest.GetDigestSize()];
        digest.DoFinal(result, 0);
        return result;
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
