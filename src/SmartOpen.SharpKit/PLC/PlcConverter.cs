using System.Buffers.Binary;

namespace SmartOpen.SharpKit.PLC;

/// <summary>字节序：西门子常用大端，三菱/欧姆龙常用小端。</summary>
public enum PlcEndianness
{
    BigEndian,
    LittleEndian
}

/// <summary>
/// PLC 报文数值转换。全部基于 <see cref="BinaryPrimitives"/>，
/// 不依赖运行平台的本机字节序。
/// </summary>
public static class PlcConverter
{
    public static short ReadInt16(ReadOnlySpan<byte> data, PlcEndianness endianness, int offset = 0)
    {
        var slice = Slice(data, offset, 2);
        return endianness switch
        {
            PlcEndianness.BigEndian => BinaryPrimitives.ReadInt16BigEndian(slice),
            PlcEndianness.LittleEndian => BinaryPrimitives.ReadInt16LittleEndian(slice),
            _ => throw new ArgumentOutOfRangeException(nameof(endianness))
        };
    }

    public static ushort ReadUInt16(ReadOnlySpan<byte> data, PlcEndianness endianness, int offset = 0)
    {
        var slice = Slice(data, offset, 2);
        return endianness switch
        {
            PlcEndianness.BigEndian => BinaryPrimitives.ReadUInt16BigEndian(slice),
            PlcEndianness.LittleEndian => BinaryPrimitives.ReadUInt16LittleEndian(slice),
            _ => throw new ArgumentOutOfRangeException(nameof(endianness))
        };
    }

    public static int ReadInt32(ReadOnlySpan<byte> data, PlcEndianness endianness, int offset = 0)
    {
        var slice = Slice(data, offset, 4);
        return endianness switch
        {
            PlcEndianness.BigEndian => BinaryPrimitives.ReadInt32BigEndian(slice),
            PlcEndianness.LittleEndian => BinaryPrimitives.ReadInt32LittleEndian(slice),
            _ => throw new ArgumentOutOfRangeException(nameof(endianness))
        };
    }

    public static uint ReadUInt32(ReadOnlySpan<byte> data, PlcEndianness endianness, int offset = 0)
    {
        var slice = Slice(data, offset, 4);
        return endianness switch
        {
            PlcEndianness.BigEndian => BinaryPrimitives.ReadUInt32BigEndian(slice),
            PlcEndianness.LittleEndian => BinaryPrimitives.ReadUInt32LittleEndian(slice),
            _ => throw new ArgumentOutOfRangeException(nameof(endianness))
        };
    }

    public static float ReadSingle(ReadOnlySpan<byte> data, PlcEndianness endianness, int offset = 0)
    {
        var slice = Slice(data, offset, 4);
        return endianness switch
        {
            PlcEndianness.BigEndian => BinaryPrimitives.ReadSingleBigEndian(slice),
            PlcEndianness.LittleEndian => BinaryPrimitives.ReadSingleLittleEndian(slice),
            _ => throw new ArgumentOutOfRangeException(nameof(endianness))
        };
    }

    public static double ReadDouble(ReadOnlySpan<byte> data, PlcEndianness endianness, int offset = 0)
    {
        var slice = Slice(data, offset, 8);
        return endianness switch
        {
            PlcEndianness.BigEndian => BinaryPrimitives.ReadDoubleBigEndian(slice),
            PlcEndianness.LittleEndian => BinaryPrimitives.ReadDoubleLittleEndian(slice),
            _ => throw new ArgumentOutOfRangeException(nameof(endianness))
        };
    }

    /// <summary>数据不足时返回 false，不抛异常。</summary>
    public static bool TryReadSingle(ReadOnlySpan<byte> data, PlcEndianness endianness, out float value, int offset = 0)
    {
        value = 0f;
        if (offset < 0 || data.Length - offset < 4)
            return false;

        value = ReadSingle(data, endianness, offset);
        return true;
    }

    public static byte[] WriteInt16(short value, PlcEndianness endianness)
    {
        var buffer = new byte[2];
        WriteInt16(buffer, value, endianness);
        return buffer;
    }

    public static byte[] WriteUInt16(ushort value, PlcEndianness endianness)
    {
        var buffer = new byte[2];
        WriteUInt16(buffer, value, endianness);
        return buffer;
    }

    public static byte[] WriteInt32(int value, PlcEndianness endianness)
    {
        var buffer = new byte[4];
        WriteInt32(buffer, value, endianness);
        return buffer;
    }

    public static byte[] WriteUInt32(uint value, PlcEndianness endianness)
    {
        var buffer = new byte[4];
        WriteUInt32(buffer, value, endianness);
        return buffer;
    }

    public static byte[] WriteSingle(float value, PlcEndianness endianness)
    {
        var buffer = new byte[4];
        WriteSingle(buffer, value, endianness);
        return buffer;
    }

    public static byte[] WriteDouble(double value, PlcEndianness endianness)
    {
        var buffer = new byte[8];
        WriteDouble(buffer, value, endianness);
        return buffer;
    }

    public static void WriteInt16(Span<byte> destination, short value, PlcEndianness endianness)
    {
        switch (endianness)
        {
            case PlcEndianness.BigEndian:
                BinaryPrimitives.WriteInt16BigEndian(destination, value);
                break;
            case PlcEndianness.LittleEndian:
                BinaryPrimitives.WriteInt16LittleEndian(destination, value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(endianness));
        }
    }

    public static void WriteUInt16(Span<byte> destination, ushort value, PlcEndianness endianness)
    {
        switch (endianness)
        {
            case PlcEndianness.BigEndian:
                BinaryPrimitives.WriteUInt16BigEndian(destination, value);
                break;
            case PlcEndianness.LittleEndian:
                BinaryPrimitives.WriteUInt16LittleEndian(destination, value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(endianness));
        }
    }

    public static void WriteInt32(Span<byte> destination, int value, PlcEndianness endianness)
    {
        switch (endianness)
        {
            case PlcEndianness.BigEndian:
                BinaryPrimitives.WriteInt32BigEndian(destination, value);
                break;
            case PlcEndianness.LittleEndian:
                BinaryPrimitives.WriteInt32LittleEndian(destination, value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(endianness));
        }
    }

    public static void WriteUInt32(Span<byte> destination, uint value, PlcEndianness endianness)
    {
        switch (endianness)
        {
            case PlcEndianness.BigEndian:
                BinaryPrimitives.WriteUInt32BigEndian(destination, value);
                break;
            case PlcEndianness.LittleEndian:
                BinaryPrimitives.WriteUInt32LittleEndian(destination, value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(endianness));
        }
    }

    public static void WriteSingle(Span<byte> destination, float value, PlcEndianness endianness)
    {
        switch (endianness)
        {
            case PlcEndianness.BigEndian:
                BinaryPrimitives.WriteSingleBigEndian(destination, value);
                break;
            case PlcEndianness.LittleEndian:
                BinaryPrimitives.WriteSingleLittleEndian(destination, value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(endianness));
        }
    }

    public static void WriteDouble(Span<byte> destination, double value, PlcEndianness endianness)
    {
        switch (endianness)
        {
            case PlcEndianness.BigEndian:
                BinaryPrimitives.WriteDoubleBigEndian(destination, value);
                break;
            case PlcEndianness.LittleEndian:
                BinaryPrimitives.WriteDoubleLittleEndian(destination, value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(endianness));
        }
    }

    /// <summary>按固定宽度反转每组字节，用于报文整体大小端互换。</summary>
    public static byte[] ConvertEndianness(ReadOnlySpan<byte> data, int groupSize = 2)
    {
        if (groupSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(groupSize));

        var result = data.ToArray();
        for (var i = 0; i + groupSize <= result.Length; i += groupSize)
            Array.Reverse(result, i, groupSize);

        return result;
    }

    public static byte[] ReverseBytes(ReadOnlySpan<byte> data)
    {
        var result = data.ToArray();
        Array.Reverse(result);
        return result;
    }

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> data, int offset, int size)
    {
        if (offset < 0)
            throw new ArgumentOutOfRangeException(nameof(offset));

        var available = data.Length - offset;
        if (available < size)
            throw new ArgumentException($"需要至少 {size} 字节，实际可用 {available} 字节。", nameof(data));

        return data.Slice(offset, size);
    }
}
