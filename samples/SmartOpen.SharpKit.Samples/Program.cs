using SmartOpen.SharpKit.EventBus;
using SmartOpen.SharpKit.Helpers;
using SmartOpen.SharpKit.Network;
using SmartOpen.SharpKit.PLC;

// 示例 1：EventBus 发布/订阅（同步 + 异步订阅者）
EventBus.Subscribe<PlcAlarmEvent>(evt => Console.WriteLine($"UI 收到报警: {evt.Message}"));
EventBus.SubscribeAsync<PlcAlarmEvent>(async evt =>
{
    await File.AppendAllTextAsync(Path.Combine(Path.GetTempPath(), "sharpkit-sample-log.txt"), evt.Message);
    Console.WriteLine("日志已异步落盘");
});

await EventBus.PublishAsync(new PlcAlarmEvent { Message = "超温警告！" });

// 示例 2：严格 IPv4 校验
string ip = "192.168.0.1";
Console.WriteLine(ip.IsStrictIPv4() ? "这是一个合法的 IPv4 地址" : "非法 IPv4 地址");

// 示例 3：PLC 字节序 / Float 解析（西门子大端）
var siemensBytes = new byte[] { 0x3F, 0x80, 0x00, 0x00 };
Console.WriteLine($"大端 Float: {PlcConverter.ReadSingle(siemensBytes, PlcEndianness.BigEndian)}");

// 示例 4：脉冲与毫米换算
Console.WriteLine($"1000 脉冲 = {MathHelper.PulsesToMm(1000, 0.01)} mm");
Console.WriteLine($"5 分钟前 = {DateTime.Now.AddMinutes(-5).ToFriendlyTime()}");

internal sealed class PlcAlarmEvent
{
    public string Message { get; set; } = string.Empty;
}
