using System;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace KaiWu.Toolkit.Network
{
/// <summary>ICMP 探测辅助；网络层失败统一返回 false，不向上抛出。主机名为空/超时参数非法仍抛参数异常（与"ping 不通"区分）。</summary>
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

    /// <summary>
    /// 判定是否网络层失败。注意：ArgumentException（如主机名格式非法）**不在其中**——
    /// 输入格式错误应当抛出，让调用方区分「写错了」与「ping 不通」。
    /// </summary>
    private static bool IsNetworkFailure(Exception ex)
        => ex is PingException
            || ex is SocketException
            || ex is InvalidOperationException
            || ex is PlatformNotSupportedException;
}
}
