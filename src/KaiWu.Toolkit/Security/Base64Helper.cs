using System;
using System.Text;

namespace KaiWu.Toolkit.Security
{
/// <summary>Base64 编解码，提供抛异常与 Try 两套接口。</summary>
public static class Base64Helper
{
    public static string Encode(string value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    }

    public static string Encode(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return Convert.ToBase64String(data);
    }

    public static byte[] DecodeToBytes(string base64)
    {
        if (base64 is null) throw new ArgumentNullException(nameof(base64));
        return Convert.FromBase64String(base64);
    }

    public static string DecodeToString(string base64)
        => Encoding.UTF8.GetString(DecodeToBytes(base64));

    public static bool IsValidBase64(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
            return false;

        try
        {
            _ = Convert.FromBase64String(base64);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool TryDecodeToString(string? base64, out string? value)
    {
        value = null;
        if (base64 is null)
            return false;

        try
        {
            value = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
}
