using System.Security.Cryptography;
using System.Text;

namespace SmartOpen.SharpKit.Security;

/// <summary>MD5 摘要，仅用于完整性校验，不用于密码存储。</summary>
public static class Md5Helper
{
    public static string ComputeHex(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return ComputeHex(Encoding.UTF8.GetBytes(value));
    }

    public static string ComputeHex(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Convert.ToHexString(MD5.HashData(data)).ToLowerInvariant();
    }

    public static byte[] ComputeBytes(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return ComputeBytes(Encoding.UTF8.GetBytes(value));
    }

    public static byte[] ComputeBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return MD5.HashData(data);
    }

    /// <summary>固定时间比较十六进制摘要，非法十六进制串返回 false。</summary>
    public static bool Verify(string value, string expectedHex)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(expectedHex))
            return false;

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(expectedHex);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(ComputeBytes(value), expected);
    }
}
