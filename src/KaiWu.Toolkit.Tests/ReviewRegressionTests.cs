using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using Xunit;
using System.ComponentModel;
using System.Text;
using KaiWu.Toolkit.Base;
using KaiWu.Toolkit.Concurrency;
using KaiWu.Toolkit.EventBus;
using KaiWu.Toolkit.Helpers;
using KaiWu.Toolkit.IO;
using KaiWu.Toolkit.Logging;
using KaiWu.Toolkit.PLC;
using KaiWu.Toolkit.Security;
using KaiWu.Toolkit.Tracing;

namespace KaiWu.Toolkit.Tests
{
/// <summary>
/// 2026-12-09 全面审查修复的回归锚点（每条对应一个已修复缺陷，防止回退）。
/// </summary>
public class ReviewRegressionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kwt-review-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    #region QueuedEventBus

    [Fact]
    public async Task QueuedEventBus_DoubleDispose_IsSafe()
    {
        var bus = new QueuedEventBus();
        await bus.DisposeAsync();
        await bus.DisposeAsync(); // 第二次 Dispose 曾抛 ObjectDisposedException
        bus.Dispose();            // 同步 Dispose 与异步混用也应安全
    }

    [Fact]
    public async Task QueuedEventBus_PublishAfterDispose_ReturnsFalse()
    {
        var bus = new QueuedEventBus();
        await bus.DisposeAsync();
        Assert.False(bus.Publish("x")); // 关闭后发布 → false，不抛异常
    }

    [Fact]
    public async Task QueuedEventBus_ConcurrentQueueVariant_CloseRaceDoesNotThrow()
    {
        // ConcurrentQueueEventQueue 关闭竞态（Release 前 Dispose）→ TryEnqueue 返回 false 而非抛 ODE
        var bus = new QueuedEventBus(new ConcurrentQueueEventQueue());
        await bus.DisposeAsync();
        Assert.False(bus.Publish("x"));
    }

    [Fact]
    public async Task QueuedEventBus_PublishByBaseType_ReachesBaseSubscriber()
    {
        // 语义与 EventBus 对齐：按编译期 typeof(T) 匹配订阅
        var bus = new QueuedEventBus();
        var received = new TaskCompletionSource<Base>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var token = bus.Subscribe<Base>(e => received.TrySetResult(e));
        bus.Publish<Base>(new Derived());
        Assert.True(received.Task.Wait(TimeSpan.FromSeconds(5))); var evt = received.Task.Result;
        Assert.IsType<Derived>(evt);
        await bus.DisposeAsync();
    }

    [Fact]
    public async Task QueuedEventBus_Dispose_WaitsForInflightAsyncSubscribers()
    {
        var bus = new QueuedEventBus();
        var finished = false;
        // 订阅者耗时不由测试控制（独立 Task.Delay），DisposeAsync 必须等它完成才能返回
        bus.SubscribeAsync<string>(async _ =>
        {
            await Task.Delay(300);
            finished = true;
        });

        Assert.True(bus.Publish("slow"));
        Thread.Sleep(50); // 确保订阅者已开始执行（在途）

        await bus.DisposeAsync();
        Assert.True(finished); // Dispose 返回时在途订阅者必然已完成
    }

    [Fact]
    public async Task QueuedEventBus_PropagatesTraceIdToSubscribers()
    {
        var bus = new QueuedEventBus();
        var captured = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var token = bus.Subscribe<string>(_ => captured.TrySetResult(TraceContext.TraceId));

        using (var scope = TraceContext.Begin())
        {
            bus.Publish("linked");
            Assert.True(captured.Task.Wait(TimeSpan.FromSeconds(5))); var traceId = captured.Task.Result;
            Assert.Equal(TraceContext.TraceId, traceId); // 发布时所在链路的 traceId 传播到订阅者
        }

        await bus.DisposeAsync();
    }

    private class Base { }
    private class Derived : Base { }

    #endregion

    #region AsyncWorkerQueue / FileLogger

    [Fact]
    public void AsyncWorkerQueue_ZeroCapacity_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new AsyncWorkerQueue<int>(_ => Task.CompletedTask, boundedCapacity: 0));

    [Fact]
    public async Task FileLogger_Flush_ConfirmsWithinTimeout()
    {
        await using var logger = new FileLogger(_dir, "app");
        for (var i = 0; i < 100; i++)
            logger.Info($"第{i}条");
        Assert.True(logger.Flush(5000)); // 旧实现等待写循环 Task，必然超时返回 false
    }

    [Fact]
    public async Task FileLogger_WriteLoop_SurvivesIoFailure()
    {
        // 先独占锁定日志文件再让 logger 写入 → 打开失败；写循环不得死亡，锁释放后仍可落盘
        await using var logger = new FileLogger(_dir, "app");
        var logFile = Path.Combine(_dir, $"app_{DateTime.Now:yyyy-MM-dd}.log");

        using (var lockStream = new FileStream(logFile, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None))
        {
            logger.Info("dropped"); // 文件被独占 → 打开失败 → 丢弃该条，循环不死
            Assert.True(logger.Flush(5000)); // Flush 确认哨兵在失败路径同样置位
        } // 释放锁

        logger.Info("recovered");
        Assert.True(logger.Flush(5000));

        await logger.DisposeAsync(); // 关闭句柄后再读文件（writer 持有写句柄，File.ReadAllText 的 FileShare.Read 与其不兼容）
        Assert.Contains("recovered", File.ReadAllText(logFile));
    }

    #endregion

    #region PlcConverter 64 位

    [Theory]
    [InlineData(PlcEndianness.BigEndian)]
    [InlineData(PlcEndianness.LittleEndian)]
    public void PlcConverter_Int64UInt64_RoundTrip(PlcEndianness endian)
    {
        const long l = -5_000_000_000L;
        const ulong ul = 18_000_000_000ul;
        var lb = PlcConverter.WriteInt64(l, endian);
        var ub = PlcConverter.WriteUInt64(ul, endian);
        Assert.Equal(8, lb.Length);
        Assert.Equal(l, PlcConverter.ReadInt64(lb, endian));
        Assert.Equal(ul, PlcConverter.ReadUInt64(ub, endian));

        Assert.True(PlcConverter.TryReadInt64(lb, endian, out var l2));
        Assert.True(PlcConverter.TryReadUInt64(ub, endian, out var u2));
        Assert.Equal(l, l2);
        Assert.Equal(ul, u2);

        Assert.False(PlcConverter.TryReadInt64(lb.AsSpan(0, 7), endian, out _)); // 数据不足
    }

    #endregion

    #region PlcAddressParser

    [Theory]
    [InlineData("D99999999999999999")] // 超 int 范围：TryParse 契约（false，不抛 OverflowException）
    [InlineData("DB1.DBD99999999999")]
    [InlineData("DBW10")]              // 裸 DB 前缀字地址 → 必须写 DB1.DBW10
    [InlineData("DBD8")]
    [InlineData("X8")]                 // 三菱 X/Y 八进制：8/9 非法
    [InlineData("Y9")]
    [InlineData("X18")]
    [InlineData("XB10")]               // X/Y 是位软元件，不携带尺寸字母
    public void PlcAddressParser_InvalidForms_ReturnFalse(string input)
        => Assert.False(PlcAddressParser.TryParse(input, out _));

    [Fact]
    public void PlcAddressParser_AcceptedFormsStillWork()
    {
        Assert.True(PlcAddressParser.TryParse("X7", out var x7));
        Assert.Equal(7, x7!.ByteOffset);
        // 八进制编号换算为十进制偏移：X10（八进制）= 8、X17（八进制）= 15
        Assert.True(PlcAddressParser.TryParse("X10", out var x10));
        Assert.Equal(8, x10!.ByteOffset);
        Assert.True(PlcAddressParser.TryParse("X17", out var x17));
        Assert.Equal(15, x17!.ByteOffset);
        Assert.True(PlcAddressParser.TryParse("D2147483647", out var d));
        Assert.Equal(int.MaxValue, d!.ByteOffset);
    }

    #endregion

    #region EnumHelper

    [Fact]
    public void EnumHelper_FromDescription_RejectsUndefinedNumbers()
    {
        Assert.Null("999".FromDescription<DeviceState>()); // Enum.TryParse 对数字串恒 true → 曾产生非法枚举实例
        Assert.Equal(DeviceState.Running, "Running".FromDescription<DeviceState>());
    }

    [Fact]
    public void EnumHelper_NegativeEnumMembers_Work()
    {
        Assert.Equal("故障", NegativeState.Fault.GetDescription()); // 负值成员曾抛 OverflowException
        Assert.Equal("5", ((NegativeState)5).GetDescription());    // 未定义 → 数字串
        Assert.Equal(NegativeState.Fault, "故障".FromDescription<NegativeState>());
        Assert.Equal(-1, (int)NegativeState.Fault.SetFlag(NegativeState.Fault, true));
    }

    [Fact]
    public void EnumHelper_FlagsCompositeName_Parses()
    {
        // "Read, Write" 组合名曾被 Enum.IsDefined 误杀返回 null
        Assert.Equal(Permissions.Read | Permissions.Write, "Read, Write".FromDescription<Permissions>());
        Assert.Equal(Permissions.Read, "读".FromDescription<Permissions>());
        Assert.Null("999".FromDescription<Permissions>()); // 未定义数字仍拒绝
        Assert.Null("Read, Exec".FromDescription<Permissions>()); // 分段含未定义名 → 拒绝
    }

    [Flags]
    private enum Permissions
    {
        [Description("读")] Read = 1,
        [Description("写")] Write = 2,
        All = Read | Write
    }

    private enum NegativeState
    {
        [Description("正常")] Normal = 1,
        [Description("故障")] Fault = -1
    }

    private enum DeviceState
    {
        [Description("运行中")] Running,
        Stopped
    }

    #endregion

    #region IO / Helpers

    [Fact]
    public void IniHelper_ReadBool_AcceptsNumericStyle()
    {
        var file = Path.Combine(_dir, "app.ini");
        Directory.CreateDirectory(_dir);
        Assert.True(IniHelper.Write(file, "Dev", "RunFlag", "1"));
        Assert.True(IniHelper.ReadBool(file, "Dev", "RunFlag")); // 1/0 写法曾解析失败回退默认值
        Assert.True(IniHelper.Write(file, "Dev", "RunFlag", "0"));
        Assert.False(IniHelper.ReadBool(file, "Dev", "RunFlag"));
        Assert.True(IniHelper.Write(file, "Dev", "RunFlag", "TRUE"));
        Assert.True(IniHelper.ReadBool(file, "Dev", "RunFlag"));
    }

    [Fact]
    public void CsvHelper_EscapeSafe_NeutralizesFormulaInjection()
    {
        Assert.Equal("'=cmd|'/C calc'!A0", CsvHelper.EscapeSafe("=cmd|'/C calc'!A0"));
        Assert.Equal("'@SUM", CsvHelper.EscapeSafe("@SUM"));
        Assert.Equal("'-1", CsvHelper.EscapeSafe("-1"));
        Assert.Equal("normal", CsvHelper.EscapeSafe("normal")); // 安全字段原样
        Assert.Equal(string.Empty, CsvHelper.EscapeSafe(null));
        // Serialize 对 null 行不抛 NRE
        IEnumerable<IEnumerable<string?>?> rows = new IEnumerable<string?>?[] { null, new[] { "a,b" } };
        Assert.Equal("\n\"a,b\"", CsvHelper.Serialize(rows));
    }

    [Fact]
    public void MathHelper_Map_ZeroRange_Throws_ExtrapolationAllowed()
    {
        Assert.Throws<ArgumentException>(() => MathHelper.Map(5, 2, 2, 0, 100)); // 零区间 → 抛异常
        Assert.Equal(50, MathHelper.Map(5, 0, 10, 0, 100));
        // 极窄区间按数学定义做外推（允许溢出语义由调用方负责），不误拦合法用法
        var extrapolated = MathHelper.Map(5, 0, 1e-300, 0, 100);
        Assert.True(!double.IsNaN(extrapolated) && !double.IsInfinity(extrapolated)); // net48 无 double.IsFinite
    }

    [Fact]
    public void PagedQuery_Skip_DoesNotOverflow()
    {
        var query = new PagedQuery { PageIndex = int.MaxValue / 1000, PageSize = 1000 };
        Assert.Equal((int.MaxValue / 1000 - 1) * 1000L, query.Skip); // long 计算，曾因 int 乘法溢出为负
        query.NextPage();                          // 上限处不再前进（曾回绕为负再被夹回第 1 页）
        Assert.Equal(int.MaxValue / 1000, query.PageIndex);
    }

    [Fact]
    public void ConfigManager_RenamedAtomicReplace_TriggersUpdated()
    {
        // 原子替换式保存（VS Code / git 风格：写临时文件后改名）只触发 Renamed——曾因此永不触发 Updated
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "cfg.json");
        File.WriteAllText(file, "{\"Name\":\"v1\"}");
        using var manager = new ConfigManager<Poco>(file);
        var fired = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Updated += _ => fired.TrySetResult(null);

        var tmp = file + ".tmp1";
        File.WriteAllText(tmp, "{\"Name\":\"v2\"}");
        if (File.Exists(file)) File.Delete(file);
        File.Move(tmp, file);

        Assert.True(fired.Task.Wait(TimeSpan.FromSeconds(3)));
        Assert.Equal("v2", manager.Config.Name);
    }

    private sealed class Poco
    {
        public string Name { get; set; } = "";
    }

    #endregion

    #region MultiEncryptHelper / Security

    [Fact]
    public void MultiEncryptHelper_TamperedMac_Fails()
    {
        // 完整性层已改为 HMAC（有密钥）；此前为无密钥 SHA-256，主动篡改者可重算摘要绕过
        var cipher = MultiEncryptHelper.Encrypt("机密", "pwd");
        var raw = Convert.FromBase64String(cipher);
        raw[raw.Length - 1] ^= 0xFF; // net48 无 ^1 后缀索引（需 Index 类型）
        Assert.False(MultiEncryptHelper.TryDecrypt(Convert.ToBase64String(raw), "pwd", out _));

        // PBKDF2 随机盐派生：相同明文两次加密密文不同
        Assert.NotEqual(MultiEncryptHelper.Encrypt("机密", "pwd"), cipher);
    }

    [Fact]
    public void AesHelper_PasswordDerived_RoundTrip_WithSalt()
    {
        // 口令派生已改 PBKDF2-SHA256 + 随机盐（密文格式 salt+iv+cipher）
        const string message = "AES 加密内容";
        var cipher = AesHelper.Encrypt(message, "password");
        Assert.True(AesHelper.TryDecrypt(cipher, "password", out var plain));
        Assert.Equal(message, plain);
        Assert.False(AesHelper.TryDecrypt(cipher, "wrong", out _));
        // salt(16) + iv(16) + 密文（PKCS7：恰好整块时补一整块填充）
        var plainLength = Encoding.UTF8.GetByteCount(message);
        var cipherLength = (plainLength / 16 + 1) * 16;
        Assert.Equal(32 + cipherLength, Convert.FromBase64String(cipher).Length);
    }

    #endregion
}
}
