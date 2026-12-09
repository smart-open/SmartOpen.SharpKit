using System;
using System.Linq;
using Xunit;
using System.ComponentModel;
using KaiWu.Toolkit.Helpers;
using KaiWu.Toolkit.PLC;

namespace KaiWu.Toolkit.Tests
{
public class EnumHelperTests
{
    private enum DeviceState
    {
        [Description("运行中")] Running,
        [Description("已停止")] Stopped,
        Paused // 无特性 → 回退枚举名
    }

    [Flags]
    private enum Permissions
    {
        None = 0,
        Read = 1,
        Write = 2,
        Execute = 4,
        All = Read | Write | Execute
    }

    [Fact]
    public void GetDescription_UsesAttributeOrName()
    {
        Assert.Equal("运行中", DeviceState.Running.GetDescription());
        Assert.Equal("已停止", DeviceState.Stopped.GetDescription());
        Assert.Equal("Paused", DeviceState.Paused.GetDescription()); // 无特性 → 枚举名
    }

    [Fact]
    public void GetDescription_CompositeFlagsValue_ReturnsNumberString()
    {
        Assert.Equal("3", ((Permissions)3).GetDescription()); // 未单独定义的组合值
    }

    [Fact]
    public void FromDescription_Parses_AndFallsBackToName()
    {
        Assert.Equal(DeviceState.Running, "运行中".FromDescription<DeviceState>());
        Assert.Equal(DeviceState.Stopped, "已停止".FromDescription<DeviceState>());
        Assert.Equal(DeviceState.Paused, "paused".FromDescription<DeviceState>()); // 按名称忽略大小写
        Assert.Null("不存在的".FromDescription<DeviceState>());
        Assert.Null(((string?)null).FromDescription<DeviceState>());
    }

    [Fact]
    public void GetDescriptions_CoversAllValues()
    {
        var list = EnumHelper.GetDescriptions<DeviceState>();
        Assert.Equal(3, list.Count);
        Assert.Equal(("运行中", DeviceState.Running), (list[0].Description, list[0].Value));
    }

    [Fact]
    public void SplitFlags_ReturnsSetDefinedBits()
    {
        var split = ((Permissions)5).SplitFlags().ToList(); // Read | Execute
        Assert.Equal(new[] { Permissions.Read, Permissions.Execute }, split);

        Assert.Empty(Permissions.None.SplitFlags()); // 0 → 无置位
        Assert.Equal(new[] { Permissions.Read, Permissions.Write, Permissions.Execute },
            Permissions.All.SplitFlags().ToList());
    }

    [Fact]
    public void CombineFlags_And_SetFlag_RoundTrip()
    {
        var combined = EnumHelper.CombineFlags(new[] { Permissions.Read, Permissions.Write });
        Assert.Equal((Permissions)3, combined);

        Assert.Equal(Permissions.All, Permissions.Read.SetFlag(Permissions.Write, true).SetFlag(Permissions.Execute, true));
        Assert.Equal(Permissions.Read, Permissions.All.SetFlag(Permissions.Write, false).SetFlag(Permissions.Execute, false));
    }
}

public class PlcAddressParserTests
{
    private static void AssertParse(string input, string area, int offset, int? bit, PlcDataSize size, int byteLength)
    {
        Assert.True(PlcAddressParser.TryParse(input, out var parsed), $"应能解析: {input}");
        Assert.NotNull(parsed);
        Assert.Equal(area, parsed!.Area);
        Assert.Equal(offset, parsed.ByteOffset);
        Assert.Equal(bit, parsed.BitIndex);
        Assert.Equal(size, parsed.Size);
        Assert.Equal(byteLength, parsed.ByteLength);
    }

    [Theory]
    [InlineData("VD20", "V", 20, null, PlcDataSize.DWord, 4)]
    [InlineData("vw20", "V", 20, null, PlcDataSize.Word, 2)]
    [InlineData("VB100", "V", 100, null, PlcDataSize.Byte, 1)]
    [InlineData("MW10", "M", 10, null, PlcDataSize.Word, 2)]
    [InlineData("MD100", "M", 100, null, PlcDataSize.DWord, 4)]
    [InlineData("QW4", "Q", 4, null, PlcDataSize.Word, 2)]
    [InlineData("IB0", "I", 0, null, PlcDataSize.Byte, 1)]
    public void Parse_SizedAddresses(string input, string area, int offset, int? bit, PlcDataSize size, int len)
        => AssertParse(input, area, offset, bit, size, len);

    [Theory]
    [InlineData("M0.7", "M", 0, 7)]
    [InlineData("M10.0", "M", 10, 0)]
    [InlineData("D100.3", "D", 100, 3)]
    [InlineData("X0", "X", 0, null)]
    [InlineData("Y5", "Y", 5, null)]
    public void Parse_BitAddresses(string input, string area, int offset, int? bit)
        => AssertParse(input, area, offset, bit, PlcDataSize.Bit, 1);

    [Theory]
    [InlineData("D100", "D", 100)]     // 三菱数据寄存器默认按字
    [InlineData("T5", "T", 5)]         // 定时器按字
    [InlineData("C10", "C", 10)]       // 计数器按字
    public void Parse_WordDefault(string input, string area, int offset)
        => AssertParse(input, area, offset, null, PlcDataSize.Word, 2);

    [Theory]
    [InlineData("DB1.DBX2.3", "DB1", 2, 3, PlcDataSize.Bit, 1)]
    [InlineData("db1.dbb4", "DB1", 4, null, PlcDataSize.Byte, 1)]
    [InlineData("DB2.DBW6", "DB2", 6, null, PlcDataSize.Word, 2)]
    [InlineData("DB2.DBD8", "DB2", 8, null, PlcDataSize.DWord, 4)]
    public void Parse_DbBlock(string input, string area, int offset, int? bit, PlcDataSize size, int len)
        => AssertParse(input, area, offset, bit, size, len);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("M")]          // 无偏移
    [InlineData("M10.8")]      // 位号 > 7
    [InlineData("MB10.0")]     // 尺寸字母与位号混用
    [InlineData("DB1")]        // 裸 DB 块编号
    [InlineData("DB1.DBX2")]   // DBX 必须带位号
    [InlineData("DB1.DBB4.2")] // 字/字节地址不带位号
    [InlineData("M-10")]       // 负偏移
    [InlineData("10M")]        // 格式颠倒
    public void InvalidAddresses_ReturnFalse(string? input)
        => Assert.False(PlcAddressParser.TryParse(input, out _));
}

public class PlcStatusParserTests
{
    [Theory]
    [InlineData(0b0000_0001, 0, true)]
    [InlineData(0b0000_0001, 1, false)]
    [InlineData(0b1000_0000, 7, true)]
    [InlineData(0xFF, 4, true)]
    public void GetBit_Byte(int value, int bitIndex, bool expected)
        => Assert.Equal(expected, PlcStatusParser.GetBit((byte)value, bitIndex));

    [Fact]
    public void GetBit_Int_Covers32Bits()
    {
        Assert.True(PlcStatusParser.GetBit(1 << 31, 31));
        Assert.True(PlcStatusParser.GetBit(1 << 15, 15));
        Assert.False(PlcStatusParser.GetBit(0, 0));
        Assert.False(PlcStatusParser.GetBit(1, 31)); // 越界 → false
        Assert.False(PlcStatusParser.GetBit(1, -1));
    }

    [Fact]
    public void SetBit_Toggle_FromBits_ToBits_RoundTrip()
    {
        Assert.Equal(0b0000_0100, PlcStatusParser.SetBit(0, 2, true));
        Assert.Equal(0b0000_0000, PlcStatusParser.SetBit(0b100, 2, false));
        Assert.Equal(0b0000_0100, PlcStatusParser.SetBit(0b100, 2, true)); // 已置位再置位不变

        Assert.Equal(0b0000_0100, PlcStatusParser.ToggleBit(0, 2));
        Assert.Equal(0, PlcStatusParser.ToggleBit(0b100, 2));

        var bits = PlcStatusParser.ToBits((byte)0b1010_0001); // 下标 0 = bit0
        Assert.Equal(new[] { true, false, false, false, false, true, false, true }, bits);
        Assert.Equal(0b1010_0001, PlcStatusParser.FromBits(bits));

        Assert.Equal(0b0000_0011, PlcStatusParser.FromBits(true, true)); // 不足 8 位补 0
        Assert.Equal(0, PlcStatusParser.SetBit(0, 8, true)); // 越界返回原值
    }

    [Fact]
    public void BitString_And_HighLowByte()
    {
        Assert.Equal("10110011", PlcStatusParser.ToBitString((byte)0b1011_0011)); // MSB→LSB 显示
        Assert.Equal("0000000011111111", PlcStatusParser.ToBitString((ushort)0x00FF));

        Assert.Equal(0xAB, PlcStatusParser.GetHighByte(0xABCD));
        Assert.Equal(0xCD, PlcStatusParser.GetLowByte(0xABCD));
    }

    [Fact]
    public void Describe_ReturnsOnFlagTexts()
    {
        // 变频器状态字示例：bit0=运行 bit1=故障 bit2=正转
        var status = (byte)0b0000_0101; // bit0 运行 + bit2 正转
        var descriptions = PlcStatusParser.Describe(status,
            (0, "运行中"), (1, "故障"), (2, "正转"));

        Assert.Equal(new[] { "运行中", "正转" }, descriptions);
    }
}
}
