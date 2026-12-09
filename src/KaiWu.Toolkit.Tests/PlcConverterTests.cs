using System;
using Xunit;
using KaiWu.Toolkit.PLC;

namespace KaiWu.Toolkit.Tests
{
public class PlcConverterTests
{
    [Fact]
    public void ReadInt32_RespectsEndianness()
    {
        var data = new byte[] { 0x12, 0x34, 0x56, 0x78 };
        Assert.Equal(0x12345678, PlcConverter.ReadInt32(data, PlcEndianness.BigEndian));
        Assert.Equal(0x78563412, PlcConverter.ReadInt32(data, PlcEndianness.LittleEndian));
    }

    [Fact]
    public void ReadSingle_ParsesBothEndianness()
    {
        var big = new byte[] { 0x3F, 0x80, 0x00, 0x00 };
        var little = new byte[] { 0x00, 0x00, 0x80, 0x3F };

        Assert.Equal(1f, PlcConverter.ReadSingle(big, PlcEndianness.BigEndian));
        Assert.Equal(1f, PlcConverter.ReadSingle(little, PlcEndianness.LittleEndian));
    }

    [Fact]
    public void WriteThenRead_RoundTrips()
    {
        Assert.Equal(
            (short)-1234,
            PlcConverter.ReadInt16(PlcConverter.WriteInt16(-1234, PlcEndianness.BigEndian), PlcEndianness.BigEndian));
        Assert.Equal(
            (ushort)65535,
            PlcConverter.ReadUInt16(PlcConverter.WriteUInt16(65535, PlcEndianness.LittleEndian), PlcEndianness.LittleEndian));
        Assert.Equal(
            0xDEADBEEFu,
            PlcConverter.ReadUInt32(PlcConverter.WriteUInt32(0xDEADBEEF, PlcEndianness.LittleEndian), PlcEndianness.LittleEndian));
        Assert.Equal(
            3.5f,
            PlcConverter.ReadSingle(PlcConverter.WriteSingle(3.5f, PlcEndianness.BigEndian), PlcEndianness.BigEndian));
        Assert.Equal(
            123.456,
            PlcConverter.ReadDouble(PlcConverter.WriteDouble(123.456, PlcEndianness.BigEndian), PlcEndianness.BigEndian));
    }

    [Fact]
    public void Offset_IsRespected()
    {
        var data = new byte[] { 0, 0, 0x12, 0x34, 0x56, 0x78 };
        Assert.Equal(0x12345678, PlcConverter.ReadInt32(data, PlcEndianness.BigEndian, 2));
    }

    [Fact]
    public void InsufficientData_ThrowsOrReturnsFalse()
    {
        var shortData = new byte[] { 1, 2 };
        Assert.Throws<ArgumentException>(() => PlcConverter.ReadInt32(shortData, PlcEndianness.BigEndian));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlcConverter.ReadInt16(shortData, PlcEndianness.BigEndian, -1));
        Assert.False(PlcConverter.TryReadSingle(shortData, PlcEndianness.BigEndian, out _));
        Assert.True(PlcConverter.TryReadSingle(new byte[4], PlcEndianness.BigEndian, out var value));
        Assert.Equal(0f, value);
    }

    [Fact]
    public void TryRead_CoversAllTypes()
    {
        var big = new byte[] { 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0 };

        Assert.True(PlcConverter.TryReadInt16(big, PlcEndianness.BigEndian, out var i16));
        Assert.Equal(0x1234, i16);
        Assert.True(PlcConverter.TryReadUInt16(big, PlcEndianness.BigEndian, out var u16, 2));
        Assert.Equal((ushort)0x5678, u16);
        Assert.True(PlcConverter.TryReadInt32(big, PlcEndianness.BigEndian, out var i32));
        Assert.Equal(0x12345678, i32);
        Assert.True(PlcConverter.TryReadUInt32(big, PlcEndianness.BigEndian, out var u32, 4));
        Assert.Equal(0x9ABCDEF0u, u32);
        Assert.True(PlcConverter.TryReadDouble(big, PlcEndianness.BigEndian, out _));
        Assert.False(PlcConverter.TryReadDouble(big, PlcEndianness.BigEndian, out _, offset: 1)); // 数据不足
        Assert.False(PlcConverter.TryReadInt16(big, PlcEndianness.BigEndian, out _, offset: -1));
    }

    [Fact]
    public void ConvertEndianness_ReversesEachGroup()
    {
        var data = new byte[] { 0x12, 0x34, 0x56, 0x78 };
        Assert.Equal(new byte[] { 0x34, 0x12, 0x78, 0x56 }, PlcConverter.ConvertEndianness(data));
        Assert.Equal(new byte[] { 0x78, 0x56, 0x34, 0x12 }, PlcConverter.ReverseBytes(data));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlcConverter.ConvertEndianness(data, 0));
    }
}
}
