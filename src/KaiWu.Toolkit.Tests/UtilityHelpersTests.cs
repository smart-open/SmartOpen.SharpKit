using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using KaiWu.Toolkit.Extensions;
using KaiWu.Toolkit.Helpers;
using KaiWu.Toolkit.Network;

namespace KaiWu.Toolkit.Tests
{
public class UtilityHelpersTests
{
    #region IpHelper（IPv4 校验唯一入口）

    [Theory]
    [InlineData("192.168.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("255.255.255.255", true)]
    [InlineData("192.168.001.1", false)] // 前导零
    [InlineData("01.2.3.4", false)]      // 前导零
    [InlineData("256.1.1.1", false)]     // 越界
    [InlineData("1.2.3", false)]         // 段数不足
    [InlineData("1.2.3.4.5", false)]     // 段数过多
    [InlineData("+1.2.3.4", false)]      // 正号
    [InlineData(" 1.2.3.4", false)]      // 空白
    [InlineData("1.2.3.a", false)]       // 非数字
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IpHelper_IsStrictIPv4(string? ip, bool expected)
        => Assert.Equal(expected, ip.IsStrictIPv4());

    #endregion

    #region NetHelper（端口校验）

    [Theory]
    [InlineData("8080", true)]
    [InlineData("0", true)]
    [InlineData("65535", true)]
    [InlineData("65536", false)]
    [InlineData("-1", false)]
    [InlineData("abc", false)]
    [InlineData(" 80", false)] // 内部含空白，NumberStyles.None 拒绝
    [InlineData(null, false)]
    public void NetHelper_IsValidPort_String(string? port, bool expected)
        => Assert.Equal(expected, NetHelper.IsValidPort(port));

    [Theory]
    [InlineData(0, true)]
    [InlineData(65535, true)]
    [InlineData(-1, false)]
    [InlineData(65536, false)]
    public void NetHelper_IsValidPort_Int(int port, bool expected)
        => Assert.Equal(expected, NetHelper.IsValidPort(port));

    #endregion

    #region StringExtensions.IsDigitCode

    [Theory]
    [InlineData("12345", 5, true)]
    [InlineData("1234", 5, false)]
    [InlineData("123456", 5, false)]
    [InlineData("12a45", 5, false)]
    [InlineData(" 12345", 5, false)]
    [InlineData("", 5, false)]
    [InlineData(null, 5, false)]
    [InlineData("123", 0, false)] // 长度非法
    [InlineData("123", -1, false)]
    public void StringExtensions_IsDigitCode(string? code, int length, bool expected)
        => Assert.Equal(expected, code.IsDigitCode(length));

    #endregion

    #region DateTimeHelper（解析与格式化）

    [Fact]
    public void DateTimeHelper_ParseExact()
    {
        Assert.Equal(new DateTime(2026, 12, 8, 13, 30, 5),
            "2026-12-08 13:30:05".ParseExact());
        Assert.Null("bad".ParseExact());
        Assert.Null(((string?)null).ParseExact());
        Assert.Null("2026-12-08".ParseExact("yyyy-MM-dd HH:mm:ss"));
        Assert.Equal(new DateTime(2026, 12, 8),
            "2026-12-08".ParseExact("yyyy-MM-dd"));
    }

    [Fact]
    public void DateTimeHelper_ToStandardString()
    {
        Assert.Equal("2026-12-08 13:30:05",
            new DateTime(2026, 12, 8, 13, 30, 5).ToStandardString());
        Assert.Equal("2026/12/08",
            new DateTime(2026, 12, 8).ToStandardString("yyyy/MM/dd"));
    }

    #endregion

    #region ObjectConverterHelper

    private enum DeviceState
    {
        Running,
        Stopped
    }

    private class ConvertSample
    {
        public string Name { get; set; } = string.Empty;
        public int Age { get; set; }
        public double Height { get; set; }
        public bool Enabled { get; set; }
        public DeviceState State { get; set; }
        public DateTime Created { get; set; }
        public int? Remark { get; set; }
    }

    [Fact]
    public void ObjectConverterHelper_DictionaryRoundTrip()
    {
        var source = new ConvertSample
        {
            Name = "设备甲",
            Age = 3,
            Height = 1.75,
            Enabled = true,
            State = DeviceState.Stopped,
            Created = new DateTime(2026, 12, 8, 13, 30, 5),
            Remark = 42
        };

        var dict = ObjectConverterHelper.ToDictionary(source);
        var restored = ObjectConverterHelper.ToObject<ConvertSample>(dict);

        Assert.Equal(source.Name, restored.Name);
        Assert.Equal(source.Age, restored.Age);
        Assert.Equal(source.Height, restored.Height);
        Assert.Equal(source.Enabled, restored.Enabled);
        Assert.Equal(source.State, restored.State);
        Assert.Equal(source.Created, restored.Created);
        Assert.Equal(source.Remark, restored.Remark);
    }

    [Fact]
    public void ObjectConverterHelper_BadFieldSkipsOnlyThatField()
    {
        var dict = new Dictionary<string, string>
        {
            ["Name"] = "甲",
            ["Age"] = "abc",   // 非法，跳过保持默认
            ["Height"] = "2.5",
            ["State"] = "stopped" // 枚举忽略大小写
        };

        var obj = ObjectConverterHelper.ToObject<ConvertSample>(dict);

        Assert.Equal("甲", obj.Name);
        Assert.Equal(0, obj.Age);
        Assert.Equal(2.5, obj.Height);
        Assert.Equal(DeviceState.Stopped, obj.State);
    }

    [Fact]
    public void ObjectConverterHelper_NullInputsSafe()
    {
        Assert.Empty(ObjectConverterHelper.ToDictionary<ConvertSample>(null));
        Assert.Empty(ObjectConverterHelper.ToDictionaryList<ConvertSample>(null));
        Assert.Empty(ObjectConverterHelper.ToObjectList<ConvertSample>(null));
        Assert.NotNull(ObjectConverterHelper.ToObject<ConvertSample>(null));
    }

    #endregion
}
}
