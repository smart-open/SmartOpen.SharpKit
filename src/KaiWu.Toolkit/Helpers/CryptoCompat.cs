using System;
using System.Security.Cryptography;

namespace KaiWu.Toolkit.Helpers
{
/// <summary>
/// net48 加密兼容工具：<c>Convert.ToHexString</c>、<c>HashData</c> 静态方法、
/// <c>RandomNumberGenerator.GetBytes(int)</c>、<c>CryptographicOperations.FixedTimeEquals</c>
/// 均为 .NET Core/5+ 独有，此处提供等价实现。
/// </summary>
public static class CryptoCompat
{
    /// <summary>
    /// 库内 PBKDF2-SHA256 的统一迭代次数（210,000 ≈ OWASP 2021 对 PBKDF2-HMAC-SHA256 的最低建议值）。
    /// 调整会使既有密文不可解（盐+迭代次数未编码进密文头），升级前须设计迁移方案。
    /// </summary>
    public const int DefaultPbkdf2Iterations = 210_000;

    /// <summary>字节数组 → 小写十六进制字符串（等价于 Convert.ToHexString(...).ToLowerInvariant()）。</summary>
    public static string ToHexLower(byte[] bytes)
    {
        if (bytes is null)
            throw new ArgumentNullException(nameof(bytes));

        var c = new char[bytes.Length * 2];
        const string hex = "0123456789abcdef";
        for (var i = 0; i < bytes.Length; i++)
        {
            c[i * 2] = hex[bytes[i] >> 4];
            c[i * 2 + 1] = hex[bytes[i] & 0x0F];
        }
        return new string(c);
    }

    /// <summary>
    /// 十六进制字符串 → 字节数组（等价于 Convert.FromHexString，.NET 5+ 才有）。
    /// 仅接受 ASCII 的 0-9/a-f/A-F：net48 的 NumberStyles.HexNumber 走 char 解析路径，
    /// 可能容忍 Unicode 十进制数字字符（如阿拉伯-印度数字），与官方语义有偏差，故手写校验。
    /// </summary>
    public static byte[] FromHex(string hex)
    {
        if (hex is null)
            throw new ArgumentNullException(nameof(hex));
        if (hex.Length % 2 != 0)
            throw new FormatException("十六进制字符串长度必须为偶数。");

        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < hex.Length; i++)
        {
            var c = hex[i];
            int value;
            if (c >= '0' && c <= '9')
                value = c - '0';
            else if (c >= 'a' && c <= 'f')
                value = c - 'a' + 10;
            else if (c >= 'A' && c <= 'F')
                value = c - 'A' + 10;
            else
                throw new FormatException($"十六进制字符串包含非法字符：'{c}'（位置 {i}）。");

            if ((i & 1) == 0)
                bytes[i / 2] = (byte)(value << 4);
            else
                bytes[i / 2] |= (byte)value;
        }
        return bytes;
    }

    /// <summary>生成 count 个密码学安全随机字节（等价于 RandomNumberGenerator.GetBytes(count)）。</summary>
    public static byte[] RandomBytes(int count)
    {
        var buffer = new byte[count];
        Rng.GetBytes(buffer);
        return buffer;
    }

    // net48 每次调用 RandomNumberGenerator.Create() 开销可观（CryptoConfig 解析），缓存复用
    private static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();

    /// <summary>SHA-256 摘要（等价于 SHA256.HashData）。</summary>
    public static byte[] Sha256(byte[] data)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(data);
    }

    /// <summary>MD5 摘要（等价于 MD5.HashData）。</summary>
    public static byte[] Md5(byte[] data)
    {
        using var md5 = MD5.Create();
        return md5.ComputeHash(data);
    }

    /// <summary>SHA-1 摘要（等价于 SHA1.HashData）。</summary>
    public static byte[] Sha1(byte[] data)
    {
        using var sha = SHA1.Create();
        return sha.ComputeHash(data);
    }

    /// <summary>SHA-384 摘要（等价于 SHA384.HashData）。</summary>
    public static byte[] Sha384(byte[] data)
    {
        using var sha = SHA384.Create();
        return sha.ComputeHash(data);
    }

    /// <summary>SHA-512 摘要（等价于 SHA512.HashData）。</summary>
    public static byte[] Sha512(byte[] data)
    {
        using var sha = SHA512.Create();
        return sha.ComputeHash(data);
    }

    /// <summary>HMAC-SHA256 摘要（等价于 HMACSHA256.HashData）。</summary>
    public static byte[] HmacSha256(byte[] key, byte[] data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(data);
    }

    /// <summary>
    /// 固定时间字节比较（等价于 CryptographicOperations.FixedTimeEquals）：
    /// 比较耗时只与长度有关，不随首个不同字节位置变化，防时序侧信道。
    /// </summary>
    public static bool FixedTimeEquals(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
            return false;

        var diff = 0;
        for (var i = 0; i < left.Length; i++)
            diff |= left[i] ^ right[i];
        return diff == 0;
    }

    /// <summary>PBKDF2 派生（等价于 Rfc2898DeriveBytes.Pbkdf2 静态方法，.NET 6+ 才有）。</summary>
    public static byte[] Pbkdf2(string password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm, int outputLength)
    {
        if (hashAlgorithm != HashAlgorithmName.SHA256)
            throw new NotSupportedException("net48 兼容实现仅支持 SHA-256。");

        using var kdf = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256);
        return kdf.GetBytes(outputLength);
    }
}
}
