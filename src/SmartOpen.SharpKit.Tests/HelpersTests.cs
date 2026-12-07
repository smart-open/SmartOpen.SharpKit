using SmartOpen.SharpKit.Helpers;

namespace SharpKit.Tests;

public class HelpersTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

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
    public void MathHelper_RejectsInvalidRanges()
    {
        Assert.Throws<ArgumentException>(() => MathHelper.Clamp(1, 10, 0));
        Assert.Throws<ArgumentException>(() => MathHelper.Map(1, 5, 5, 0, 10));
    }
}
