using System;
using Xunit;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.Tests
{
public class HelpersTests
{
    private static readonly DateTime Now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ToFriendlyTime_ReturnsRelativeDescription()
    {
        Assert.Equal("刚刚", Now.AddSeconds(-30).ToFriendlyTime(Now));
        Assert.Equal("5 分钟前", Now.AddMinutes(-5).ToFriendlyTime(Now));
        Assert.Equal("3 小时前", Now.AddHours(-3).ToFriendlyTime(Now));
        Assert.Equal("10 天前", Now.AddDays(-10).ToFriendlyTime(Now));
        Assert.Equal("2 个月前", Now.AddDays(-60).ToFriendlyTime(Now));
        Assert.Equal("2 年前", Now.AddDays(-730).ToFriendlyTime(Now));
        Assert.Equal("刚刚", Now.AddMinutes(5).ToFriendlyTime(Now));
    }

    [Fact]
    public void UnixMilliseconds_RoundTrip()
    {
        var utc = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(utc, DateTimeHelper.FromUnixMilliseconds(utc.ToUnixMilliseconds()));
        Assert.Equal(0L, DateTimeHelper.FromUnixMilliseconds(0).ToUnixMilliseconds());
    }

    [Fact]
    public void DayBoundaries_AreCorrect()
    {
        var value = new DateTime(2026, 12, 7, 15, 30, 45);
        Assert.Equal(new DateTime(2026, 12, 7), value.StartOfDay());
        Assert.Equal(new DateTime(2026, 12, 7, 23, 59, 59, 999).AddTicks(9999), value.EndOfDay());
    }

    [Fact]
    public void MathHelper_ConversionsAndClamp()
    {
        Assert.Equal(10d, MathHelper.PulsesToMm(1000, 0.01));
        Assert.Equal(1000L, MathHelper.MmToPulses(10, 0.01));
        Assert.Equal(-1000L, MathHelper.MmToPulses(-10, 0.01));
        Assert.Equal(10d, MathHelper.Clamp(15, 0, 10));
        Assert.Equal(0d, MathHelper.Clamp(-5, 0, 10));
        Assert.Equal(5d, MathHelper.Map(5, 0, 10, 0, 10));
        Assert.Equal(115d, MathHelper.Map(5, 0, 10, 100, 130));
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void MathHelper_RejectsInvalidPulseRatio(double ratio)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.PulsesToMm(1, ratio));
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.MmToPulses(1, ratio));
    }

    [Fact]
    public void MathHelper_IsZero_ToleranceSemantics()
    {
        // 精确零与负零
        Assert.True(MathHelper.IsZero(0d));
        Assert.True(MathHelper.IsZero(-0d));
        // 容差内（含边界）判定为零
        Assert.True(MathHelper.IsZero(1e-10));
        Assert.True(MathHelper.IsZero(-1e-10));
        Assert.True(MathHelper.IsZero(1e-9));
        Assert.True(MathHelper.IsZero(-1e-9));
        // 超出容差
        Assert.False(MathHelper.IsZero(1e-8));
        Assert.False(MathHelper.IsZero(-1e-8));
        // 自定义容差
        Assert.True(MathHelper.IsZero(0.001, tolerance: 0.01));
        Assert.False(MathHelper.IsZero(0.1, tolerance: 0.01));
        // NaN 与无穷恒为 false（不因容差比较误判）
        Assert.False(MathHelper.IsZero(double.NaN));
        Assert.False(MathHelper.IsZero(double.PositiveInfinity));
        Assert.False(MathHelper.IsZero(double.NegativeInfinity));
        // 非法容差（负/NaN/无穷）抛异常
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.IsZero(1d, tolerance: -1e-9));
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.IsZero(1d, tolerance: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.IsZero(1d, tolerance: double.PositiveInfinity));
    }

    [Fact]
    public void MathHelper_IsZero_FloatAndDecimalOverloads()
    {
        // float：默认容差 1e-6（float 精度 ~7 位有效数字，1e-9 无判定意义）
        Assert.True(MathHelper.IsZero(0f));
        Assert.True(MathHelper.IsZero(-0f));
        Assert.True(MathHelper.IsZero(1e-7f));
        Assert.True(MathHelper.IsZero(-1e-6f));
        Assert.False(MathHelper.IsZero(1e-5f));
        Assert.False(MathHelper.IsZero(float.NaN));
        Assert.False(MathHelper.IsZero(float.PositiveInfinity));
        Assert.True(MathHelper.IsZero(0.01f, tolerance: 0.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.IsZero(1f, tolerance: -1e-6f));
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.IsZero(1f, tolerance: float.NaN));

        // decimal：无 NaN/无穷概念，负容差抛异常
        Assert.True(MathHelper.IsZero(0m));
        Assert.True(MathHelper.IsZero(0.0000000001m));
        Assert.True(MathHelper.IsZero(-0.000000001m));
        Assert.False(MathHelper.IsZero(0.00001m));
        Assert.True(MathHelper.IsZero(0.5m, tolerance: 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => MathHelper.IsZero(1m, tolerance: -0.1m));
    }

    [Fact]
    public void MathHelper_RejectsInvalidRanges()
    {
        Assert.Throws<ArgumentException>(() => MathHelper.Clamp(1, 10, 0));
        Assert.Throws<ArgumentException>(() => MathHelper.Map(1, 5, 5, 0, 10));
    }
}
}
