using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SmartOpen.SharpKit.Network;

/// <summary>ICMP 探测辅助；网络层异常统一返回 false，不向上抛出。</summary>
public static class PingHelper
{
    public static bool Ping(string host, int timeoutMs = 1000)
    {
        ValidateArguments(host, timeoutMs);

        try
        {
            using var ping = new Ping();
            var reply = ping.Send(host, timeoutMs, new byte[32], new PingOptions(64, true));
            return reply.Status == IPStatus.Success;
        }
        catch (Exception ex) when (IsNetworkFailure(ex))
        {
            return false;
        }
    }

    public static async Task<bool> PingAsync(string host, int timeoutMs = 1000)
    {
        ValidateArguments(host, timeoutMs);

        try
        {
            using var ping = new Ping();
            var reply = await ping
                .SendPingAsync(host, timeoutMs, new byte[32], new PingOptions(64, true))
                .ConfigureAwait(false);
            return reply.Status == IPStatus.Success;
        }
        catch (Exception ex) when (IsNetworkFailure(ex))
        {
            return false;
        }
    }

    private static void ValidateArguments(string host, int timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("主机名或地址不能为空。", nameof(host));

        if (timeoutMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeoutMs));
    }

    private static bool IsNetworkFailure(Exception ex)
        => ex is PingException
            or SocketException
            or ArgumentException
            or InvalidOperationException
            or PlatformNotSupportedException;
}
