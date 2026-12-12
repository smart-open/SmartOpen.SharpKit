using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using KaiWu.Toolkit.EventBus;
using KaiWu.Toolkit.Exceptions;
using KaiWu.Toolkit.Helpers;
using KaiWu.Toolkit.IdGeneration;
using KaiWu.Toolkit.IO;
using KaiWu.Toolkit.Network;
using KaiWu.Toolkit.Ofd;
using KaiWu.Toolkit.Pdf;
using KaiWu.Toolkit.PLC;
using KaiWu.Toolkit.Printing;
using KaiWu.Toolkit.Security;
using KaiWu.Toolkit.TcpPipeline;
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

        // 示例 7：ID 生成器（雪花算法 / MongoDB ObjectId / UUIDv7 / 时间戳+计数器）
        var snowflake = new SnowflakeIdGenerator(workerId: 1);
        Console.WriteLine($"雪花 ID: {snowflake.NextId()}");
        Console.WriteLine($"ObjectId: {MongoObjectId.New().ToHexString()}");
        Console.WriteLine($"UUIDv7: {UuidHelper.NewUuidV7()}");
        Console.WriteLine($"时间戳+计数器: {new TimestampCounterIdGenerator().NextId()}");

        // 示例 8：统一异常体系（KwException 分类 + 任意异常归一化）
        try
        {
            throw new KwCommunicationException("PLC 连接失败",
                remoteEndPoint: "192.168.0.10:502", errorCode: "COMM-1001");
        }
        catch (KwCommunicationException ex)
        {
            Console.WriteLine(ex.ToDetailedString(includeStackTrace: false));
        }
        KwException unified = new IOException("配置文件读取失败").ToKwException();
        Console.WriteLine($"归一化: {unified.GetType().Name}, 根因={unified.GetRootMessage()}");

        // 示例 9：业务场景异常（按业务场景分类）
        try
        {
            throw new KwBusinessException("PLC 读取失败", BusinessScenario.DeviceCommunication,
                scenarioDetail: "读取 DB1.DBW0", errorCode: "DEV-1001");
        }
        catch (KwBusinessException biz) when (biz.Scenario == BusinessScenario.DeviceCommunication)
        {
            Console.WriteLine(biz.ToDetailedString(includeStackTrace: false));
        }

        // 示例 10：管线化 TCP 客户端（Netty 风格插件链）——纯管线演示，无需真实设备
        var captured = new List<byte[]>();
        var tcpPipeline = new ChannelPipeline((msg, _) =>
            {
                lock (captured) captured.Add((byte[])msg);
                return Task.CompletedTask;
            })
            .AddLast("lineEncoder", new LineEncoder())
            .AddLast("stringEncoder", new Utf8StringEncoder());
        await tcpPipeline.SendOutboundAsync("READ V100");
        Console.WriteLine($"出站编码结果: {BitConverter.ToString(captured[0])}（内容 + 换行符）");

        // 示例 11：打印模板 → PDF / OFD 导出（PDF 写入走 PDFsharp 位图页，OFD 按 GB/T 33190 零依赖读写）
        string outputDir = Path.Combine(Path.GetTempPath(), "kaiwu-sample-export");
        Directory.CreateDirectory(outputDir);

        var template = new PrintTemplate { Name = "出货单模板", PageWidthMm = 210, PageHeightMm = 297 }
            .Add(new TextElement { X = 20, Y = 20, Width = 150, Height = 10, Content = "出货单（{{OrderNo}}）", FontSizePt = 16, Bold = true })
            .Add(new LineElement { X = 20, Y = 35, Width = 170, Height = 0 })
            .Add(new TextElement { X = 20, Y = 42, Width = 170, Height = 8, Content = "客户：{{Customer}}  重量：{{Weight}}" });

        string pdfPath = Path.Combine(outputDir, "出货单.pdf");
        PdfWriterHelper.SaveFromTemplate(template,
            new { OrderNo = "A20261211", Customer = "华东机加工厂", Weight = "12.5 kg" },
            pdfPath, title: "出货单");
        Console.WriteLine($"PDF 已导出: {pdfPath}");

        var ofdDocument = new OfdDocument { Title = "出货单", Author = "KaiWu 示例", PageWidthMm = 210, PageHeightMm = 297 };
        ofdDocument.AddPage()
            .Add(new OfdTextObject { X = 20, Y = 20, Width = 150, Height = 10, Text = "出货单（A20261211）", FontSizePt = 16 })
            .Add(new OfdLineObject { X = 20, Y = 35, Width = 170, Height = 0 });
        string ofdPath = Path.Combine(outputDir, "出货单.ofd");
        OfdWriter.Save(ofdDocument, ofdPath);
        Console.WriteLine($"OFD 已导出: {ofdPath}");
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
