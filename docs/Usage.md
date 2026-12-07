# SmartOpen.SharpKit 使用指南

核心库同时面向 `net9.0`（跨平台）与 `net9.0-windows`（含 WinForms 辅助）两个目标框架。除 WinForms 外，所有模块在跨平台目标下均可用。

## EventBus

```csharp
using SmartOpen.SharpKit.EventBus;

public record Alarm(string Message);

// 订阅，返回的 IDisposable 可用于退订
using var token = EventBus.Subscribe<Alarm>(e => Console.WriteLine(e.Message));
using var asyncToken = EventBus.SubscribeAsync<Alarm>(async e => await LogAsync(e));

// 异常隔离：任何订阅者抛异常都不会中断其他订阅者，错误通过 OnError 上报
EventBus.OnError += args => Console.Error.WriteLine($"{args.EventType}: {args.Exception.Message}");

EventBus.Publish(new Alarm("超温"));
await EventBus.PublishAsync(new Alarm("超温"));

token.Dispose();        // 退订
EventBus.Clear();       // 清空所有订阅（测试/模块卸载时使用）
```

`Publish` 同步等待同步订阅者，异步订阅者以 fire-and-forget 方式执行；`PublishAsync` 依次 `await` 全部订阅者。发布时对订阅集合取快照，因此发布过程中订阅/退订不会影响当前这一轮。

## Extensions

```csharp
using SmartOpen.SharpKit.Extensions;

int port = "8080".ToIntOrDefault(80);        // 8080
int fallback = "abc".ToIntOrDefault(80);     // 80
"这是一段很长的文字".Truncate(4);             // "这是一段..."
"".IsNullOrWhiteSpace();                     // true
"Verbose".ToEnum<LogLevel>(LogLevel.Info);   // 解析失败返回默认值
```

## Network

```csharp
using SmartOpen.SharpKit.Network;

"192.168.0.1".IsStrictIPv4();      // true
"192.168.001.1".IsStrictIPv4();    // false（前导零）
"256.1.1.1".IsStrictIPv4();        // false（越界）

if ("10.0.0.1".TryParseIPv4(out var bytes))
    Console.WriteLine(bytes.Length); // 4

bool ok = PingHelper.Ping("127.0.0.1", timeoutMs: 500);
bool okAsync = await PingHelper.PingAsync("127.0.0.1", timeoutMs: 500);
```

`PingHelper` 对网络异常返回 `false`，不会抛出；仅 `timeoutMs <= 0` 抛出 `ArgumentOutOfRangeException`。

## PLC

```csharp
using SmartOpen.SharpKit.PLC;

var siemens = new byte[] { 0x3F, 0x80, 0x00, 0x00 };  // float 1.0f，大端
float a = PlcConverter.ReadSingle(siemens, PlcEndianness.BigEndian);    // 1.0f

var mitsubishi = new byte[] { 0x00, 0x00, 0x80, 0x3F }; // 小端
float b = PlcConverter.ReadSingle(mitsubishi, PlcEndianness.LittleEndian); // 1.0f

byte[] payload = PlcConverter.WriteInt32(0x12345678, PlcEndianness.BigEndian);
int value = PlcConverter.ReadInt32(payload, PlcEndianness.BigEndian);
```

支持 `Int16/UInt16/Int32/UInt32/Single/Double` 的读写、`TryReadSingle` 安全读取及 `ReverseBytes` 整段反转。所有读写基于 `BinaryPrimitives`，不依赖平台字节序。

## Security

```csharp
using SmartOpen.SharpKit.Security;

string md5 = Md5Helper.ComputeHex("abc");  // 900150983cd24fb0d6963f7d28e17f72
string b64 = Base64Helper.Encode("hello");
string text = Base64Helper.DecodeToString(b64);

string cipher = AesHelper.Encrypt("工控数据", "strong-password");
if (AesHelper.TryDecrypt(cipher, "strong-password", out var plain))
    Console.WriteLine(plain);
```

AES 使用 CBC + PKCS7，随机 IV 前置写入密文，密钥由口令经 SHA-256 派生；解密失败通过 `TryDecrypt` 返回 `false`。

## IO

```csharp
using SmartOpen.SharpKit.IO;

var rows = CsvHelper.Parse("name,value\n\"a,b\",1\n"); // [["name","value"],["a,b","1"]]
string csv = CsvHelper.Serialize(new[] { new[] { "name", "value" }, new[] { "a,b", "1" } });

// IniHelper 基于 Win32 API，仅 Windows 可用
if (OperatingSystem.IsWindows())
{
    IniHelper.Write("settings.ini", "PLC", "Ip", "192.168.0.1");
    string ip = IniHelper.Read("settings.ini", "PLC", "Ip", "127.0.0.1");
    int port = IniHelper.ReadInt("settings.ini", "PLC", "Port", 102);
}
```

## Helpers

```csharp
using SmartOpen.SharpKit.Helpers;

DateTime.Now.AddMinutes(-5).ToFriendlyTime();   // "5 分钟前"
DateTimeHelper.FromUnixMilliseconds(0);         // 1970-01-01 00:00:00 UTC
DateTime.Now.StartOfDay();                      // 当天 00:00:00

MathHelper.PulsesToMm(1000, 0.01);              // 10.0 mm
MathHelper.MmToPulses(10, 0.01);                // 1000
MathHelper.Clamp(15, 0, 10);                    // 10
```

## WinForms（仅 `net9.0-windows`）

```csharp
using SmartOpen.SharpKit.WinForms;

// 工作线程中安全更新 UI；控件已释放时静默跳过
label.InvokeIfRequired(() => label.Text = "完成");
textBox.BeginInvokeIfRequired(() => textBox.Text = "完成");
label.SetTextSafe("完成");
```
