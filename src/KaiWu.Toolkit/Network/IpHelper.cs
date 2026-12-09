using System;
namespace KaiWu.Toolkit.Network
{
/// <summary>IP 地址校验，严格模式拒绝前导零、空格、越界与段数不符。</summary>
public static class IpHelper
{
    /// <summary>判断是否为严格合法的 IPv4 地址。</summary>
    public static bool IsStrictIPv4(this string? ip) => TryParseIPv4(ip, out _);

    /// <summary>严格解析 IPv4；成功时输出 4 字节数组。</summary>
    public static bool TryParseIPv4(this string? ip, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrEmpty(ip))
            return false;
        var value_ip = ip!; // C# 8 流分析无法从 IsNullOrEmpty 传播非空，取局部非空变量

        var result = new byte[4];
        var octetIndex = 0;
        var start = 0;

        for (var i = 0; i <= value_ip.Length; i++)
        {
            if (i != value_ip.Length && value_ip[i] != '.')
                continue;

            if (!TryParseOctet(value_ip.AsSpan(start, i - start), out var value) || octetIndex >= 4)
                return false;

            result[octetIndex++] = value;
            start = i + 1;
        }

        if (octetIndex != 4)
            return false;

        bytes = result;
        return true;
    }

    private static bool TryParseOctet(ReadOnlySpan<char> part, out byte value)
    {
        value = 0;
        if (part.Length == 0 || part.Length > 3)
            return false;

        // 除 "0" 自身外不允许前导零，避免 "001" 这类模糊写法。
        if (part.Length > 1 && part[0] == '0')
            return false;

        var number = 0;
        foreach (var c in part)
        {
            if (c < '0' || c > '9')
                return false;

            number = number * 10 + (c - '0');
        }

        if (number > 255)
            return false;

        value = (byte)number;
        return true;
    }
}
}
