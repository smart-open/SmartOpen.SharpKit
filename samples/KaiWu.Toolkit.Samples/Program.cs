using System;
using System.IO;
using System.Threading.Tasks;
using KaiWu.Toolkit.EventBus;
using KaiWu.Toolkit.Helpers;
using KaiWu.Toolkit.IO;
using KaiWu.Toolkit.Network;
using KaiWu.Toolkit.PLC;
using KaiWu.Toolkit.Security;
using EB = KaiWu.Toolkit.EventBus.EventBus;

namespace KaiWu.Toolkit.Samples
{
/// <summary>上手示例：dotnet run 即可体验 EventBus/PLC/加密/配置等核心功能（net48 + C# 8.0）。</summary>
internal static class Program
{
    private static async Task Main()
    {
        // 示例 1：EventBus 发布/订阅（同步 + 异步订阅者）
        EB.Subscribe<PlcAlarmEvent>(evt => Console.WriteLine($"UI 收到报警: {evt.Message}"));
        EB.SubscribeAsync<PlcAlarmEvent>(async evt =>
        {
            await Task.Run(() => File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "kaiwu-toolkit-sample-log.txt"), evt.Message));
            Console.WriteLine("日志已异步落盘");
        });

        await EB.PublishAsync(new PlcAlarmEvent { Message = "超温警告！" });

        // 示例 2：严格 IPv4 校验
        string ip = "192.168.0.1";
        Console.WriteLine(ip.IsStrictIPv4() ? "这是一个合法的 IPv4 地址" : "非法 IPv4 地址");

        // 示例 3：PLC 字节序 / Float 解析（西门子大端）
        var siemensBytes = new byte[] { 0x3F, 0x80, 0x00, 0x00 };
        Console.WriteLine($"大端 Float: {PlcConverter.ReadSingle(siemensBytes, PlcEndianness.BigEndian)}");

        // 示例 4：脉冲与毫米换算
        Console.WriteLine($"1000 脉冲 = {MathHelper.PulsesToMm(1000, 0.01)} mm");
        Console.WriteLine($"5 分钟前 = {DateTime.Now.AddMinutes(-5).ToFriendlyTime()}");

        // 示例 5：AES 口令加密（PBKDF2 派生 + 随机盐，Try 语义不抛异常）
        string cipher = AesHelper.Encrypt("机密参数", "strong-password");
        if (AesHelper.TryDecrypt(cipher, "strong-password", out string? plain))
            Console.WriteLine($"AES 解密: {plain}");

        // 示例 6：配置管理（JSON 落盘 + 文件变更自动重载）
        var cfgPath = Path.Combine(Path.GetTempPath(), "kaiwu-sample-cfg.json");
        using (var config = new ConfigManager<SampleConfig>(cfgPath))
        {
            config.Config.AppName = "开物示例";
            config.Save(config.Config);
            Console.WriteLine($"配置已保存: {config.Config.AppName} → {cfgPath}");
        }
    }
}

internal sealed class PlcAlarmEvent
{
    public string Message { get; set; } = string.Empty;
}

internal sealed class SampleConfig
{
    public string AppName { get; set; } = "";
}
}
