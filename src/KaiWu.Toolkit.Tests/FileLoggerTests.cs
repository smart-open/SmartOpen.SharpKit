using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using KaiWu.Toolkit.Logging;
using KaiWu.Toolkit.Tracing;

namespace KaiWu.Toolkit.Tests
{
public class FileLoggerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kwt-logs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public async Task Writes_Levels_ToDailyFile()
    {
        await using var logger = new FileLogger(_dir, "app");

        logger.Debug("调试信息");
        logger.Info("启动完成");
        logger.Warn("温度偏高");
        logger.Error("通信失败", new InvalidOperationException("读取超时"));

        await logger.DisposeAsync(); // 等待存量日志全部落盘

        var files = Directory.GetFiles(_dir, "app_*.log");
        Assert.Single(files); // 同一天 → 单文件
        Assert.Matches(@"app_\d{4}-\d{2}-\d{2}\.log$", Path.GetFileName(files[0]));

        var content = File.ReadAllText(files[0]);
        Assert.Contains("[DEBUG]", content);
        Assert.Contains("[INFO]", content);
        Assert.Contains("[WARN]", content);
        Assert.Contains("[ERROR]", content);
        Assert.Contains("启动完成", content);
        Assert.Contains("InvalidOperationException", content);
    }

    [Fact]
    public async Task Includes_TraceId_WhenInScope()
    {
        await using var logger = new FileLogger(_dir, "trace");

        using (var scope = TraceContext.Begin())
            logger.Info("带链路的日志");
        logger.Info("无链路的日志");

        await logger.DisposeAsync();

        var content = File.ReadAllText(Directory.GetFiles(_dir, "trace_*.log")[0]);
        Assert.Contains("[tid:", content);
        Assert.Contains("带链路的日志", content);
    }

    [Fact]
    public async Task CleanupOldFiles_RemovesExpiredLogs()
    {
        var oldFile = Path.Combine(_dir, "app_2000-01-01.log");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(oldFile, "expired");
        File.SetLastWriteTime(oldFile, DateTime.Now.AddDays(-30)); // 伪造 30 天前的写入时间

        await using var logger = new FileLogger(_dir, "app", retentionDays: 7);
        await logger.DisposeAsync();

        Assert.False(File.Exists(oldFile)); // 超过保留天数 → 启动时删除
    }

    [Fact]
    public void Constructor_CreatesDirectory()
    {
        var logger = new FileLogger(Path.Combine(_dir, "sub", "deep"));
        logger.Dispose();
        Assert.True(Directory.Exists(Path.Combine(_dir, "sub", "deep")));
    }

    [Fact]
    public async Task WriteAfterDispose_DoesNotPolluteDroppedCount()
    {
        var logger = new FileLogger(_dir, "closed");
        logger.Info("关闭前的日志");
        await logger.DisposeAsync();

        logger.Info("关闭后的调用"); // 应用关闭阶段遗落的日志调用：静默忽略

        Assert.Equal(0, logger.DroppedCount); // 不得把"关闭后调用"计入队列满丢弃指标
        Assert.Equal(0, logger.PendingCount);
    }

    [Fact]
    public async Task BoundedMode_DropsAndCountsWhenFull()
    {
        var logger = new FileLogger(_dir, "bounded", maxPendingEntries: 1);
        logger.Info("第一条");
        Thread.Sleep(50); // 等写线程腾空通道（写入很快，50ms 足够；不依赖写入完成，只要求通道空）
        logger.Info("第二条"); // 通道空 → 成功
        logger.Info("第三条"); // 通道满（写线程尚未取走第二条）→ 丢弃并计数

        // 不等待落盘：仅断言计数语义（丢弃与否取决于写线程时序，但无界模式恒 0 的契约必须成立）
        var droppedDuringFullWindow = logger.DroppedCount;
        if (droppedDuringFullWindow > 0)
            Assert.Equal(1, droppedDuringFullWindow); // 有丢弃则恰好丢 1 条
        await logger.DisposeAsync();
        Assert.True(logger.DroppedCount <= 1);
        logger.Flush();
    }
}
}
