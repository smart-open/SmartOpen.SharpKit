using System;
using System.Globalization;

namespace KaiWu.Toolkit.Network
{
/// <summary>
/// 网络参数校验帮助类（端口校验）。IPv4 校验统一由 <see cref="IpHelper"/> 提供。
/// </summary>
public static class NetHelper
{
    /// <summary>校验端口（字符串）是否合法：纯数字 0-65535。</summary>
    public static bool IsValidPort(string? port)
        => int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && IsValidPort(value);

    /// <summary>校验端口（整数）是否合法：0-65535。</summary>
    public static bool IsValidPort(int port)
        => port >= 0 && port <= 65535;
}
}
