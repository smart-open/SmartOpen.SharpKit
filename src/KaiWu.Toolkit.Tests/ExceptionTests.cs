using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.Serialization.Formatters.Binary;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Xunit;
using KaiWu.Toolkit.Exceptions;

namespace KaiWu.Toolkit.Tests
{
public class ExceptionTests
{
    #region KwException 基类

    [Fact]
    public void KwException_Defaults_NoErrorCode()
    {
        var before = DateTimeOffset.Now.AddSeconds(-1);
        var ex = new KwException("发生故障");
        var after = DateTimeOffset.Now.AddSeconds(1);

        Assert.Equal("发生故障", ex.Message);
        Assert.Null(ex.ErrorCode);
        Assert.Null(ex.InnerException);
        Assert.InRange(ex.OccurredAt, before, after);
    }

    [Fact]
    public void KwException_FullConstructor_PreservesAllFields()
    {
        var inner = new InvalidOperationException("内部原因");
        var ex = new KwException("通信失败", "COMM-1001", inner);

        Assert.Equal("通信失败", ex.Message);
        Assert.Equal("COMM-1001", ex.ErrorCode);
        Assert.Same(inner, ex.InnerException);
    }

    [Fact]
    public void KwException_BinarySerialization_RoundTrip()
    {
        var original = new KwException("序列化测试", "CFG-002");

        KwException restored = RoundTrip(original);

        Assert.Equal(original.Message, restored.Message);
        Assert.Equal(original.ErrorCode, restored.ErrorCode);
        Assert.Equal(original.OccurredAt, restored.OccurredAt);
    }

    [Fact]
    public void KwException_BinarySerialization_PreservesInnerException()
    {
        var original = new KwException("外层", null, new KwIOException("内层"));

        KwException restored = RoundTrip(original);

        var inner = Assert.IsType<KwIOException>(restored.InnerException);
        Assert.Equal("内层", inner.Message);
    }

    #endregion

    #region 分类异常（按类型 catch 分流）

    [Fact]
    public void CategorizedExceptions_ExtraFields_Preserved()
    {
        var arg = new KwArgumentException("参数 X 非法", parameterName: "X", errorCode: "ARG-001");
        Assert.Equal("X", arg.ParameterName);
        Assert.Equal("ARG-001", arg.ErrorCode);

        var comm = new KwCommunicationException("连不上设备", remoteEndPoint: "192.168.0.10:502");
        Assert.Equal("192.168.0.10:502", comm.RemoteEndPoint);

        var timeout = new KwTimeoutException("读取超时", elapsedMilliseconds: 5000);
        Assert.Equal(5000, timeout.ElapsedMilliseconds);

        var noElapsed = new KwTimeoutException("读取超时");
        Assert.Null(noElapsed.ElapsedMilliseconds);
    }

    [Fact]
    public void CategorizedExceptions_BinarySerialization_ExtraFieldsRoundTrip()
    {
        var comm = RoundTrip(new KwCommunicationException("通信", "COM3", "COMM-9", new TimeoutException("内")));
        Assert.Equal("COM3", comm.RemoteEndPoint);
        Assert.Equal("COMM-9", comm.ErrorCode);
        Assert.IsType<TimeoutException>(comm.InnerException);

        var timeout = RoundTrip(new KwTimeoutException("超时", 1234));
        Assert.Equal(1234, timeout.ElapsedMilliseconds);

        var nullElapsed = RoundTrip(new KwTimeoutException("超时"));
        Assert.Null(nullElapsed.ElapsedMilliseconds);

        // 回归锚定：负耗时构造即拒绝（序列化以 -1 作 null 哨兵，允许负值会造成显式 -1 往返后变 null）
        Assert.Throws<ArgumentOutOfRangeException>(() => new KwTimeoutException("超时", -1));

        var arg = RoundTrip(new KwArgumentException("参数", "Y"));
        Assert.Equal("Y", arg.ParameterName);
    }

    #endregion

    #region ToKwException 归一化（BCL 异常 → 分类异常类型）

    [Theory]
    [InlineData(typeof(ArgumentException), typeof(KwArgumentException))]
    [InlineData(typeof(ArgumentNullException), typeof(KwArgumentException))]
    [InlineData(typeof(TimeoutException), typeof(KwTimeoutException))]
    [InlineData(typeof(SocketException), typeof(KwCommunicationException))]
    [InlineData(typeof(WebException), typeof(KwCommunicationException))]
    [InlineData(typeof(HttpRequestException), typeof(KwCommunicationException))]
    [InlineData(typeof(IOException), typeof(KwIOException))]
    [InlineData(typeof(UnauthorizedAccessException), typeof(KwIOException))]
    [InlineData(typeof(FormatException), typeof(KwDataFormatException))]
    [InlineData(typeof(InvalidCastException), typeof(KwDataFormatException))]
    [InlineData(typeof(OverflowException), typeof(KwDataFormatException))]
    [InlineData(typeof(JsonException), typeof(KwDataFormatException))]
    [InlineData(typeof(CryptographicException), typeof(KwSecurityException))]
    [InlineData(typeof(SecurityException), typeof(KwSecurityException))]
    [InlineData(typeof(InvalidOperationException), typeof(KwOperationException))]
    [InlineData(typeof(ObjectDisposedException), typeof(KwOperationException))]
    [InlineData(typeof(NotImplementedException), typeof(KwOperationException))]
    [InlineData(typeof(SynchronizationLockException), typeof(KwConcurrencyException))]
    [InlineData(typeof(SemaphoreFullException), typeof(KwConcurrencyException))]
    [InlineData(typeof(OperationCanceledException), typeof(KwException))] // 无专用取消类型 → 基类
    [InlineData(typeof(Exception), typeof(KwException))]                  // 未识别类型 → 基类
    public void ToKwException_MapsBclExceptionTypes(Type sourceType, Type expectedKwType)
    {
        Exception ex;
        try
        {
            ex = (Exception)Activator.CreateInstance(sourceType, "测试消息")!;
        }
        catch (MissingMethodException)
        {
            ex = (Exception)Activator.CreateInstance(sourceType)!; // 个别类型无 (string) 构造（如 SocketException）
        }

        KwException wrapped = ex.ToKwException();

        Assert.Equal(expectedKwType, wrapped.GetType());
        Assert.Same(ex, wrapped.InnerException); // 原异常保留为内部异常
    }

    [Fact]
    public void ToKwException_WrapsBclException_KeepsMessageAndInner()
    {
        var original = new FormatException("解析失败");
        KwException wrapped = original.ToKwException("FMT-1");

        Assert.IsType<KwDataFormatException>(wrapped);
        Assert.Equal("解析失败", wrapped.Message);
        Assert.Equal("FMT-1", wrapped.ErrorCode);
        Assert.Same(original, wrapped.InnerException);
    }

    [Fact]
    public void ToKwException_AlreadyKwException_ReturnsSameInstance()
    {
        var original = new KwOperationException("已是开物异常", errorCode: "OP-1");
        Assert.Same(original, original.ToKwException("NEW-CODE")); // 错误码参数对 Kw 异常忽略
    }

    [Fact]
    public void ToKwException_NullInput_Throws()
    {
        Exception? nullException = null;
        Assert.Throws<ArgumentNullException>(() => nullException!.ToKwException());
    }

    #endregion

    #region GetRoot / GetRootMessage

    [Fact]
    public void GetRoot_WalksToInnermost()
    {
        var root = new IOException("磁盘故障");
        var wrapped = new KwOperationException("操作失败", root);
        Assert.Same(root, wrapped.GetRoot());

        var noInner = new KwException("无内部");
        Assert.Same(noInner, noInner.GetRoot());
    }

    [Fact]
    public void GetRootMessage_StripsAggregateShell()
    {
        var aggregate = new AggregateException("One or more errors occurred.",
            new KwCommunicationException("设备无响应"));
        Assert.Equal("设备无响应", aggregate.GetRootMessage());
        Assert.Equal("磁盘故障", new KwException("外", new Exception("中", new IOException("磁盘故障"))).GetRootMessage());
    }

    #endregion

    #region ToDetailedString

    [Fact]
    public void ToDetailedString_ContainsTypeCodeMessage()
    {
        var ex = new KwCommunicationException("连接超时", "10.0.0.5:502", "COMM-1",
            new TimeoutException("内部超时"));

        string detail = ex.ToDetailedString(includeStackTrace: false);

        Assert.Contains("KwCommunicationException", detail);
        Assert.Contains("COMM-1", detail);
        Assert.Contains("连接超时", detail);
        Assert.Contains("↳ [TimeoutException] 内部超时", detail);
        Assert.DoesNotContain("堆栈", detail);
    }

    [Fact]
    public void ToDetailedString_IncludeStackTrace_WhenRequested()
    {
        string detail;
        try
        {
            throw new KwOperationException("带堆栈");
        }
        catch (KwOperationException caught)
        {
            detail = caught.ToDetailedString();
        }

        Assert.Contains("堆栈:", detail);
    }

    #endregion

    #region TryRun

    [Fact]
    public void TryRun_Action_Success_ReturnsTrueNoError()
    {
        var executed = false;
        bool ok = ExceptionExtensions.TryRun(() => executed = true, out KwException? error);

        Assert.True(ok);
        Assert.True(executed);
        Assert.Null(error);
    }

    [Fact]
    public void TryRun_Action_KwException_PassedThrough_OriginalInstance()
    {
        var original = new KwTimeoutException("超时", 100, "T-1");
        bool ok = ExceptionExtensions.TryRun(() => throw original, out KwException? error);

        Assert.False(ok);
        Assert.Same(original, error);
    }

    [Fact]
    public void TryRun_Action_BclException_WrappedAndNotThrown()
    {
        bool ok = ExceptionExtensions.TryRun(() => throw new IOException("IO 失败"), out KwException? error);

        Assert.False(ok);
        Assert.IsType<KwIOException>(error);
        Assert.IsType<IOException>(error!.InnerException);
    }

    [Fact]
    public void TryRun_Func_Success_ReturnsValue()
    {
        bool ok = ExceptionExtensions.TryRun(() => 42, out int result, out KwException? error);

        Assert.True(ok);
        Assert.Equal(42, result);
        Assert.Null(error);
    }

    [Fact]
    public void TryRun_Func_Failure_ReturnsDefaultAndError()
    {
        bool ok = ExceptionExtensions.TryRun<object?>(() => throw new KwDataFormatException("坏报文"),
            out object? result, out KwException? error);

        Assert.False(ok);
        Assert.Null(result);
        Assert.IsType<KwDataFormatException>(error);
    }

    #endregion

    #region KwBusinessException 业务场景异常

    [Fact]
    public void KwBusinessException_Fields_Preserved()
    {
        var ex = new KwBusinessException("PLC 读取失败", BusinessScenario.DeviceCommunication, "读取 DB1.DBW0");

        Assert.Equal(BusinessScenario.DeviceCommunication, ex.Scenario);
        Assert.Equal("读取 DB1.DBW0", ex.ScenarioDetail);
        Assert.Null(ex.ErrorCode);
        Assert.Null(ex.InnerException);
    }

    [Fact]
    public void KwBusinessException_ErrorCodeAndInner_Preserved()
    {
        var inner = new TimeoutException("底层超时");
        var ex = new KwBusinessException("设备读取超时", BusinessScenario.DeviceCommunication,
            errorCode: "DEV-1001", innerException: inner);

        Assert.Equal("DEV-1001", ex.ErrorCode);
        Assert.Same(inner, ex.InnerException);
        Assert.Null(ex.ScenarioDetail);
    }

    [Fact]
    public void KwBusinessException_ScenarioCatchable_FilterByScenario()
    {
        // 先赋给 Action 再传入，避免 xUnit 将 throw 语句 lambda 解析到已过时的 Func<Task> 重载
        Action throwBusiness = () => { throw new KwBusinessException("配方不存在", BusinessScenario.Recipe, "配方 A 线体"); };
        KwBusinessException captured = Assert.Throws<KwBusinessException>(throwBusiness);

        Assert.Equal(BusinessScenario.Recipe, captured.Scenario);
        Assert.Equal("配方不存在", captured.Message);
    }

    [Fact]
    public void KwBusinessException_BinarySerialization_RoundTrip()
    {
        var original = new KwBusinessException("第三方接口 5xx", BusinessScenario.ThirdParty, "厂商 SDK 调用",
            "3RD-1", new IOException("网络中断"));

        KwBusinessException restored = RoundTrip(original);

        Assert.Equal(original.Scenario, restored.Scenario);
        Assert.Equal(original.ScenarioDetail, restored.ScenarioDetail);
        Assert.Equal(original.ErrorCode, restored.ErrorCode);
        Assert.IsType<IOException>(restored.InnerException);
    }

    [Fact]
    public void KwBusinessException_ToDetailedString_ContainsScenario()
    {
        var ex = new KwBusinessException("数据库连接失败", BusinessScenario.Database, scenarioDetail: "本地 SQLite",
            errorCode: "DB-1");

        string detail = ex.ToDetailedString(includeStackTrace: false);

        Assert.Contains("场景=Database(本地 SQLite)", detail);
        Assert.Contains("DB-1", detail);
    }

    [Fact]
    public void KwBusinessException_WithoutDetail_NoScenarioSuffix()
    {
        var ex = new KwBusinessException("登录超时", BusinessScenario.Auth);

        string detail = ex.ToDetailedString(includeStackTrace: false);

        Assert.Contains("场景=Auth", detail);
        Assert.DoesNotContain("场景=Auth(", detail);
    }

    #endregion

    /// <summary>二进制序列化往返（BinaryFormatter，net48 场景验证 [Serializable] 完整性）。</summary>
    private static T RoundTrip<T>(T value) where T : Exception
    {
        using var stream = new MemoryStream();
        var formatter = new BinaryFormatter();
        formatter.Serialize(stream, value);
        stream.Position = 0;
        return (T)formatter.Deserialize(stream)!;
    }
}
}
