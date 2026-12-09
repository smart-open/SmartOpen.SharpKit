using System;
using System.Threading.Tasks;
using Xunit;
using KaiWu.Toolkit.Network;

namespace KaiWu.Toolkit.Tests
{
public class NetworkTests
{
    [Theory]
    [InlineData("192.168.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("255.255.255.255")]
    [InlineData("10.1.2.3")]
    public void IsStrictIPv4_AcceptsValidAddresses(string ip)
        => Assert.True(ip.IsStrictIPv4());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("192.168.1")]
    [InlineData("192.168.1.1.1")]
    [InlineData("192.168.001.1")]
    [InlineData("256.1.1.1")]
    [InlineData(" 192.168.1.1")]
    [InlineData("192 .168.1.1")]
    [InlineData("192.168.1.")]
    [InlineData("1.2.3.a")]
    [InlineData("0x7f.0.0.1")]
    [InlineData("-1.2.3.4")]
    public void IsStrictIPv4_RejectsInvalidAddresses(string? ip)
        => Assert.False(ip.IsStrictIPv4());

    [Fact]
    public void TryParseIPv4_ReturnsFourBytes()
    {
        Assert.True("192.168.0.1".TryParseIPv4(out var bytes));
        Assert.Equal(new byte[] { 192, 168, 0, 1 }, bytes);

        Assert.False("bad".TryParseIPv4(out var empty));
        Assert.Empty(empty);
    }

    [Fact]
    public async Task PingHelper_ValidatesArguments()
    {
        Assert.Throws<ArgumentException>(() => PingHelper.Ping("  "));
        Assert.Throws<ArgumentOutOfRangeException>(() => PingHelper.Ping("127.0.0.1", 0));
        await Assert.ThrowsAsync<ArgumentException>(() => PingHelper.PingAsync("", 100));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => PingHelper.PingAsync("127.0.0.1", -1));
    }
}
}
