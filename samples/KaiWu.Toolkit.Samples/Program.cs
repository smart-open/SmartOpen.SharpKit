using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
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
/// <summary>
/// 上手示例：dotnet run 即可体验 EventBus/PLC/加密/配置等核心功能（net48 + C# 8.0）。
/// <para>附目检打印入口（backlog T-1）：dotnet run -- print [打印机名] 或 -- print-dialog，
/// 用于在有打印机的机器上目检 PrintHelper 打印原点修复（OriginAtMargins=true）的版面一致性。</para>
/// </summary>
internal static class Program
{
    private static async Task Main(string[] args)
    {
        // 目检入口：首参为 print / print-dialog 时只运行打印目检流程（不跑原有示例 1~11）；
        // 无参数时行为与历史版本完全一致（跑原有示例）。
        if (args.Length > 0)
        {
            RunPrintInspection(args);
            return;
        }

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

    /// <summary>
    /// 目检打印入口（backlog T-1）：验证 PrintHelper 打印原点修复（OriginAtMargins=true）后，
    /// 打印输出与 PDF 导出版面一致（重点：位置对齐、无内容被推入不可打印区）。
    /// <para>子命令：print = 默认打印机直打（走 PrintTemplate → PrintBitmaps 修复点）；
    /// print &lt;打印机名&gt; = 指定打印机直打；print-dialog = 弹出系统打印对话框
    /// （走 PrintTemplateWithDialog 修复点，须在专用 STA 线程执行）。
    /// 无参数跑 Program 时走原有示例，不进本流程；非法参数只打用法说明（纯演示，不含断言）。</para>
    /// </summary>
    private static void RunPrintInspection(string[] args)
    {
        string command = args[0];
        // print 可带 1 个打印机名参数；print-dialog 不带参数；其余一律按非法参数打用法说明
        if (command == "print" ? args.Length > 2
            : command == "print-dialog" ? args.Length > 1
            : true)
        {
            PrintInspectionUsage();
            return;
        }
        string? printerName = command == "print" && args.Length == 2 ? args[1] : null;

        var dataSource = new { OrderNo = "A20261211", Customer = "华东机加工厂", Weight = "12.5 kg" };
        PrintTemplate template = BuildOriginAtMarginsInspectionTemplate();

        Console.WriteLine("=== OriginAtMargins 打印原点修复目检（backlog T-1）===");
        Console.WriteLine("模板：A4 纵向 210 x 297 mm，Name=" + template.Name);
        PrintInspectionGuidance();

        // 同一模板导出 PDF 对照件：打印完成后与打印件逐点比对版面一致性
        string exportDir = Path.Combine(Path.GetTempPath(), "kaiwu-print-inspection");
        Directory.CreateDirectory(exportDir);
        string pdfPath = Path.Combine(exportDir, "OriginAtMargins目检模板.pdf");
        PdfWriterHelper.SaveFromTemplate(template, dataSource, pdfPath, title: "OriginAtMargins 目检模板");
        Console.WriteLine($"PDF 对照件已导出: {pdfPath}");
        Console.WriteLine();

        if (command == "print")
        {
            Console.WriteLine(printerName is null
                ? "正在用默认打印机直打（PrintTemplate → PrintBitmaps，修复点：OriginAtMargins=true）..."
                : $"正在用打印机「{printerName}」直打（PrintTemplate → PrintBitmaps，修复点：OriginAtMargins=true）...");
            try
            {
                PrintHelper.PrintTemplate(template, dataSource, printerName);
                Console.WriteLine("打印任务已提交至打印队列，完成后请按上述判据目检。");
            }
            catch (InvalidOperationException ex)
            {
                // 无打印机/Spooler 未启动等环境属预期分支：报出原因即可，不强行打成功
                Console.WriteLine($"打印未执行（预期分支，本机无可用打印机时常见）：{ex.Message}");
            }
        }
        else
        {
            Console.WriteLine("弹出系统打印对话框（PrintTemplateWithDialog，修复点：OriginAtMargins=true；专用 STA 线程执行，打印完成前不退出）...");
            RunStaPrintDialog(template, dataSource);
        }
    }

    /// <summary>
    /// 构造目检模板：A4 纵向，内容 = 示例 11 出货单元素 + 定位标记
    /// （顶部带刻度标尺线 + 四角红色短十字），供直尺比对打印原点是否对齐模板毫米坐标系。
    /// </summary>
    private static PrintTemplate BuildOriginAtMarginsInspectionTemplate()
    {
        var template = new PrintTemplate { Name = "OriginAtMargins 目检模板", PageWidthMm = 210, PageHeightMm = 297 };

        // 顶部标尺线：距上边 10mm 处一条横线，自距左边 10mm 延伸至 200mm，每 10mm 一个向下 2mm 短刻度
        template.Add(new LineElement { Name = "标尺主线", X = 10, Y = 10, Width = 190, Height = 0, LineWidth = 0.3 });
        for (int mm = 10; mm <= 200; mm += 10)
            template.Add(new LineElement { Name = "标尺刻度" + mm + "mm", X = mm, Y = 10, Width = 0, Height = 2, LineWidth = 0.3 });

        // 示例 11 出货单内容（与 PDF/OFD 导出同一模板口径）
        template.Add(new TextElement { X = 20, Y = 20, Width = 150, Height = 10, Content = "出货单（{{OrderNo}}）", FontSizePt = 16, Bold = true });
        template.Add(new LineElement { X = 20, Y = 35, Width = 170, Height = 0 });
        template.Add(new TextElement { X = 20, Y = 42, Width = 170, Height = 8, Content = "客户：{{Customer}}  重量：{{Weight}}" });

        // 四角红色短十字定位标记（后画覆盖先画，压在标题文本上也保持可辨）
        AddCrossMark(template, "左上", 20, 20);
        AddCrossMark(template, "右上", 190, 20);
        AddCrossMark(template, "左下", 20, 270);
        AddCrossMark(template, "右下", 190, 270);
        return template;
    }

    /// <summary>在 (centerX, centerY) mm 处追加一个臂长 3mm 的红色短十字（横线 + 竖线两个 LineElement）。</summary>
    private static void AddCrossMark(PrintTemplate template, string label, double centerX, double centerY)
    {
        const double arm = 3; // 十字臂长（毫米）
        string red = "#FF0000";
        template.Add(new LineElement { Name = label + "十字横线", X = centerX - arm, Y = centerY, Width = arm * 2, Height = 0, Color = red, LineWidth = 0.3 });
        template.Add(new LineElement { Name = label + "十字竖线", X = centerX, Y = centerY - arm, Width = 0, Height = arm * 2, Color = red, LineWidth = 0.3 });
    }

    /// <summary>在专用 STA 线程执行 PrintTemplateWithDialog（弹出 WinForms 打印对话框，MTA 线程会抛异常）；线程 Join 返回即打印已完成（document.Print 同步阻塞）。</summary>
    private static void RunStaPrintDialog(PrintTemplate template, object dataSource)
    {
        bool? confirmed = null;
        Exception? failure = null;
        var staThread = new Thread(() =>
        {
            try
            {
                confirmed = PrintHelper.PrintTemplateWithDialog(template, dataSource);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();
        if (failure != null)
            Console.WriteLine($"打印对话框流程异常：{failure.GetType().Name}: {failure.Message}");
        else if (confirmed == true)
            Console.WriteLine("打印任务已提交至打印队列，完成后请按上述判据目检。");
        else
            Console.WriteLine("已在打印对话框取消，未打印。");
    }

    /// <summary>打印目检子命令用法说明（无非法参数时不会走到）。</summary>
    private static void PrintInspectionUsage()
    {
        Console.WriteLine("用法：");
        Console.WriteLine("  dotnet run --project samples/KaiWu.Toolkit.Samples                  # 运行原有示例 1~11（无参数时）");
        Console.WriteLine("  dotnet run --project samples/KaiWu.Toolkit.Samples -- print         # 目检模板用默认打印机直打");
        Console.WriteLine("  dotnet run --project samples/KaiWu.Toolkit.Samples -- print <打印机名>  # 指定打印机直打");
        Console.WriteLine("  dotnet run --project samples/KaiWu.Toolkit.Samples -- print-dialog  # 弹出系统打印对话框打印");
    }

    /// <summary>输出目检判据：四角十字中心直尺比对期望坐标（允差 ±2mm）+ 标尺刻度 + 不可打印区裁切检查 + 与 PDF 对照。</summary>
    private static void PrintInspectionGuidance()
    {
        Console.WriteLine();
        Console.WriteLine("目检判据（打印完成后用直尺量打印件）：");
        Console.WriteLine("1. 四角红色十字中心期望坐标（十字中心距纸边距离，允差 ±2mm）：");
        Console.WriteLine("   左上 (20, 20) mm   —— 距左边 20mm、距上边 20mm");
        Console.WriteLine("   右上 (190, 20) mm  —— 距左边 190mm、距上边 20mm（即距右边 20mm）");
        Console.WriteLine("   左下 (20, 270) mm  —— 距左边 20mm、距上边 270mm（即距下边 27mm）");
        Console.WriteLine("   右下 (190, 270) mm —— 距左边 190mm、距上边 270mm（即距右边 20mm、距下边 27mm）");
        Console.WriteLine("2. 顶部标尺：主线在距上边 10mm 处，自距左边 10mm 延伸至 200mm；每 10mm 一个短刻度，刻度所在位置即期望毫米数。");
        Console.WriteLine("3. 不得有内容被裁切进打印机不可打印区；已知风险：若打印机硬边距大于模板边缘留白，四角十字可能被裁缺角——记录具体缺失方位即可。");
        Console.WriteLine("4. 打印件与下方 PDF 对照件版面一致（位置对齐、比例一致）。");
        Console.WriteLine();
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
