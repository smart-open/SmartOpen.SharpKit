using System;

namespace KaiWu.Toolkit.PLC
{
/// <summary>
/// net48 兼容的大/小端数值读写（.NET Framework 无 <c>BinaryPrimitives</c>，netstandard2.1 独有）。
/// 语义与 BinaryPrimitives 一致：不依赖本机字节序，长度不足抛异常由调用方保证。
/// </summary>
internal static class EndianCodec
{
    // ---- 16 位 ----
    public static short ReadInt16BigEndian(ReadOnlySpan<byte> b) => (short)((b[0] << 8) | b[1]);
    public static short ReadInt16LittleEndian(ReadOnlySpan<byte> b) => (short)(b[0] | (b[1] << 8));
    public static ushort ReadUInt16BigEndian(ReadOnlySpan<byte> b) => (ushort)((b[0] << 8) | b[1]);
    public static ushort ReadUInt16LittleEndian(ReadOnlySpan<byte> b) => (ushort)(b[0] | (b[1] << 8));

    // ---- 32 位（先按 uint 组装，规避符号位移的扩展位污染，再 unchecked 收窄） ----
    public static int ReadInt32BigEndian(ReadOnlySpan<byte> b)
        => unchecked((int)((uint)(b[0] << 24) | (uint)(b[1] << 16) | (uint)(b[2] << 8) | b[3]));
    public static int ReadInt32LittleEndian(ReadOnlySpan<byte> b)
        => unchecked((int)((uint)b[0] | (uint)(b[1] << 8) | (uint)(b[2] << 16) | (uint)(b[3] << 24)));
    public static uint ReadUInt32BigEndian(ReadOnlySpan<byte> b)
        => unchecked((uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]));
    public static uint ReadUInt32LittleEndian(ReadOnlySpan<byte> b)
        => unchecked((uint)(b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24)));

    // ---- 64 位 ----
    public static long ReadInt64BigEndian(ReadOnlySpan<byte> b) => unchecked((long)ReadUInt64BigEndian(b));
    public static long ReadInt64LittleEndian(ReadOnlySpan<byte> b) => unchecked((long)ReadUInt64LittleEndian(b));
    public static ulong ReadUInt64BigEndian(ReadOnlySpan<byte> b)
        => ((ulong)b[0] << 56) | ((ulong)b[1] << 48) | ((ulong)b[2] << 40) | ((ulong)b[3] << 32)
         | ((ulong)b[4] << 24) | ((ulong)b[5] << 16) | ((ulong)b[6] << 8) | b[7];
    public static ulong ReadUInt64LittleEndian(ReadOnlySpan<byte> b)
        => ((ulong)b[7] << 56) | ((ulong)b[6] << 48) | ((ulong)b[5] << 40) | ((ulong)b[4] << 32)
         | ((ulong)b[3] << 24) | ((ulong)b[2] << 16) | ((ulong)b[1] << 8) | b[0];

    // ---- 浮点：显式布局联合体把 float/double 与同宽整数重解释（net48 无 Int32BitsToSingle/DoubleToInt64Bits 重载），
    // 复用整数端序路径，读/写全程零分配（原实现每次调用分配临时数组，PLC 高频轮询下 GC 压力显著） ----
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
    private struct FloatBits
    {
        [System.Runtime.InteropServices.FieldOffset(0)] public float Float;
        [System.Runtime.InteropServices.FieldOffset(0)] public int Int;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
    private struct DoubleBits
    {
        [System.Runtime.InteropServices.FieldOffset(0)] public double Double;
        [System.Runtime.InteropServices.FieldOffset(0)] public long Long;
    }

    public static float ReadSingleBigEndian(ReadOnlySpan<byte> b)
    {
        var u = new FloatBits { Int = unchecked((int)ReadUInt32BigEndian(b)) };
        return u.Float;
    }

    public static float ReadSingleLittleEndian(ReadOnlySpan<byte> b)
    {
        var u = new FloatBits { Int = unchecked((int)ReadUInt32LittleEndian(b)) };
        return u.Float;
    }

    public static double ReadDoubleBigEndian(ReadOnlySpan<byte> b)
    {
        var u = new DoubleBits { Long = unchecked((long)ReadUInt64BigEndian(b)) };
        return u.Double;
    }

    public static double ReadDoubleLittleEndian(ReadOnlySpan<byte> b)
    {
        var u = new DoubleBits { Long = unchecked((long)ReadUInt64LittleEndian(b)) };
        return u.Double;
    }

    // ---- 写入 ----
    public static void WriteInt16BigEndian(Span<byte> d, short v) { d[0] = (byte)(v >> 8); d[1] = (byte)v; }
    public static void WriteInt16LittleEndian(Span<byte> d, short v) { d[0] = (byte)v; d[1] = (byte)(v >> 8); }
    public static void WriteUInt16BigEndian(Span<byte> d, ushort v) { d[0] = (byte)(v >> 8); d[1] = (byte)v; }
    public static void WriteUInt16LittleEndian(Span<byte> d, ushort v) { d[0] = (byte)v; d[1] = (byte)(v >> 8); }

    public static void WriteInt32BigEndian(Span<byte> d, int v)
    {
        d[0] = (byte)(v >> 24); d[1] = (byte)(v >> 16); d[2] = (byte)(v >> 8); d[3] = (byte)v;
    }
    public static void WriteInt32LittleEndian(Span<byte> d, int v)
    {
        d[0] = (byte)v; d[1] = (byte)(v >> 8); d[2] = (byte)(v >> 16); d[3] = (byte)(v >> 24);
    }
    public static void WriteUInt32BigEndian(Span<byte> d, uint v)
    {
        d[0] = (byte)(v >> 24); d[1] = (byte)(v >> 16); d[2] = (byte)(v >> 8); d[3] = (byte)v;
    }
    public static void WriteUInt32LittleEndian(Span<byte> d, uint v)
    {
        d[0] = (byte)v; d[1] = (byte)(v >> 8); d[2] = (byte)(v >> 16); d[3] = (byte)(v >> 24);
    }

    public static void WriteInt64BigEndian(Span<byte> d, long v) { WriteUInt64BigEndian(d, unchecked((ulong)v)); }
    public static void WriteInt64LittleEndian(Span<byte> d, long v) { WriteUInt64LittleEndian(d, unchecked((ulong)v)); }
    public static void WriteUInt64BigEndian(Span<byte> d, ulong v)
    {
        d[0] = (byte)(v >> 56); d[1] = (byte)(v >> 48); d[2] = (byte)(v >> 40); d[3] = (byte)(v >> 32);
        d[4] = (byte)(v >> 24); d[5] = (byte)(v >> 16); d[6] = (byte)(v >> 8); d[7] = (byte)v;
    }
    public static void WriteUInt64LittleEndian(Span<byte> d, ulong v)
    {
        d[0] = (byte)v; d[1] = (byte)(v >> 8); d[2] = (byte)(v >> 16); d[3] = (byte)(v >> 24);
        d[4] = (byte)(v >> 32); d[5] = (byte)(v >> 40); d[6] = (byte)(v >> 48); d[7] = (byte)(v >> 56);
    }

    public static void WriteSingleBigEndian(Span<byte> d, float v)
        => WriteInt32BigEndian(d, new FloatBits { Float = v }.Int);

    public static void WriteSingleLittleEndian(Span<byte> d, float v)
        => WriteInt32LittleEndian(d, new FloatBits { Float = v }.Int);

    public static void WriteDoubleBigEndian(Span<byte> d, double v)
        => WriteInt64BigEndian(d, new DoubleBits { Double = v }.Long);

    public static void WriteDoubleLittleEndian(Span<byte> d, double v)
        => WriteInt64LittleEndian(d, new DoubleBits { Double = v }.Long);
}
}
