using System;
using System.IO;
using System.Threading.Tasks;
using System.Xml.Serialization;
using Xunit;
using KaiWu.Toolkit.IO;

namespace KaiWu.Toolkit.Tests
{
public class ConfigManagerTests : IDisposable
{
    public class AppConfig // XmlSerializer 要求 public 类型
    {
        public string Ip { get; set; } = "192.168.0.1";
        public int Port { get; set; } = 502;
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kwt-config-" + Guid.NewGuid().ToString("N"));

    public ConfigManagerTests() => Directory.CreateDirectory(_dir); // 直接 WriteAllText 的用例需要目录先存在
    private string JsonPath => Path.Combine(_dir, "config.json");
    private string XmlPath => Path.Combine(_dir, "config.xml");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void Json_SaveLoad_RoundTrip()
    {
        using var manager = new ConfigManager<AppConfig>(JsonPath);
        Assert.True(manager.Save(new AppConfig { Ip = "10.0.0.2", Port = 4840 }));

        using var reloaded = new ConfigManager<AppConfig>(JsonPath);
        Assert.Equal("10.0.0.2", reloaded.Config.Ip);
        Assert.Equal(4840, reloaded.Config.Port);
    }

    [Fact]
    public void Xml_SaveLoad_RoundTrip()
    {
        using var manager = new ConfigManager<AppConfig>(XmlPath);
        Assert.True(manager.Save(new AppConfig { Ip = "127.0.0.1", Port = 102 }),
            $"Save 失败: {manager.LastError}");

        using var reloaded = new ConfigManager<AppConfig>(XmlPath);
        Assert.Equal("127.0.0.1", reloaded.Config.Ip);
        Assert.Equal(102, reloaded.Config.Port);
    }

    [Fact]
    public void MissingFile_FallsBackToDefaultInstance()
    {
        using var manager = new ConfigManager<AppConfig>(JsonPath);
        Assert.Equal("192.168.0.1", manager.Config.Ip); // 默认值
        Assert.False(File.Exists(JsonPath));            // 不主动落盘
    }

    [Fact]
    public void Reload_TriggersUpdatedEvent()
    {
        File.WriteAllText(JsonPath, "{\"Ip\":\"1.2.3.4\",\"Port\":123}");
        using var manager = new ConfigManager<AppConfig>(JsonPath);

        var fired = 0;
        manager.Updated += _ => fired++;
        manager.Reload();

        Assert.Equal(1, fired);
        Assert.Equal("1.2.3.4", manager.Config.Ip);
    }

    [Fact]
    public void SaveAndNotify_TriggersUpdatedEvent()
    {
        using var manager = new ConfigManager<AppConfig>(JsonPath);
        var received = new TaskCompletionSource<AppConfig>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Updated += c => received.TrySetResult(c);

        Assert.True(manager.SaveAndNotify(new AppConfig { Ip = "5.6.7.8" }));
        Assert.True(received.Task.Wait(TimeSpan.FromSeconds(3))); var config = received.Task.Result;
        Assert.Equal("5.6.7.8", config.Ip);
    }

    [Fact]
    public void FileChange_TriggersUpdatedEvent()
    {
        using var manager = new ConfigManager<AppConfig>(JsonPath);
        manager.Save(new AppConfig { Ip = "old" });

        var received = new TaskCompletionSource<AppConfig>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Updated += c => received.TrySetResult(c);

        File.WriteAllText(JsonPath, "{\"Ip\":\"external\",\"Port\":999}"); // 外部修改文件

        Assert.True(received.Task.Wait(TimeSpan.FromSeconds(10))); var config = received.Task.Result; // 300ms 防抖 + watcher
        Assert.Equal("external", config.Ip);
        Assert.Equal(999, manager.Config.Port);
    }

    [Fact]
    public void CorruptedFile_FallsBackToDefault()
    {
        File.WriteAllText(JsonPath, "{{{not-json");
        using var manager = new ConfigManager<AppConfig>(JsonPath);
        Assert.Equal("192.168.0.1", manager.Config.Ip); // 回退默认实例，不抛异常
        Assert.NotNull(manager.LastError); // 构造路径解析失败也必须可诊断
    }

    [Fact]
    public void Reload_CorruptedFile_KeepsOldConfigAndReportsError()
    {
        File.WriteAllText(JsonPath, "{\"Ip\":\"10.0.0.5\",\"Port\":502}");
        using var manager = new ConfigManager<AppConfig>(JsonPath);
        Assert.Equal("10.0.0.5", manager.Config.Ip);

        // 外部把文件写成损坏 JSON（模拟杀毒扫描写入途中/半截内容）
        File.WriteAllText(JsonPath, "{{{not-json");
        manager.Reload();

        Assert.Equal("10.0.0.5", manager.Config.Ip); // 关键：保留旧值，不得重置为默认
        Assert.Equal(502, manager.Config.Port);
        Assert.NotNull(manager.LastError); // 失败可诊断

        manager.Reload();
        // 文件仍损坏：继续保留旧值
        Assert.Equal("10.0.0.5", manager.Config.Ip);
    }

    [Fact]
    public void Reload_AfterFileDeleted_FallsBackToDefault()
    {
        File.WriteAllText(JsonPath, "{\"Ip\":\"10.0.0.5\",\"Port\":502}");
        using var manager = new ConfigManager<AppConfig>(JsonPath);

        File.Delete(JsonPath);
        manager.Reload();

        Assert.Equal("192.168.0.1", manager.Config.Ip); // 文件被删除：回退默认（原有语义）
        Assert.Null(manager.LastError); // 删除非错误
    }

    [Fact]
    public void IndependentDispose_DoesNotRemoveSharedRegistration()
    {
        var shared = ConfigManager<AppConfig>.GetShared(JsonPath);
        using var independent = new ConfigManager<AppConfig>(JsonPath);
        independent.Dispose(); // 独立实例 Dispose 不得踢掉共享注册表条目

        var again = ConfigManager<AppConfig>.GetShared(JsonPath);
        Assert.Same(shared, again); // 否则同路径会出现双 watcher、事件双广播
        shared.Dispose();
        var next = ConfigManager<AppConfig>.GetShared(JsonPath);
        Assert.NotSame(shared, next);
        next.Dispose();
    }

    [Fact]
    public void GetShared_SamePath_ReturnsSameInstance()
    {
        var a = ConfigManager<AppConfig>.GetShared(JsonPath);
        var b = ConfigManager<AppConfig>.GetShared(JsonPath);
        Assert.Same(a, b);
        a.Dispose(); // Dispose 后从共享表移除
        var c = ConfigManager<AppConfig>.GetShared(JsonPath);
        Assert.NotSame(a, c);
        c.Dispose();
    }
}
}
