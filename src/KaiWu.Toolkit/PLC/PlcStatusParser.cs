using System;
using System.Collections.Generic;
using System.Linq;
namespace KaiWu.Toolkit.PLC
{
/// <summary>
/// 字节/字的位状态解析（bit0 = 最低位，与 PLC 位地址约定一致）。
/// 适用于状态字解析（如变频器运行/故障/正反转位）、报警字展开等场景。
/// </summary>
public static class PlcStatusParser
{
    // —— 读取位 ——

    /// <summary>读取字节中某一位（bitIndex 0-7，bit0 为最低位）；越界返回 false。</summary>
    public static bool GetBit(byte value, int bitIndex)
        => bitIndex >= 0 && bitIndex < 8 && (value & (1 << bitIndex)) != 0;

    /// <summary>读取整数中某一位（bitIndex 0-31）；越界返回 false。</summary>
    public static bool GetBit(int value, int bitIndex)
        => bitIndex >= 0 && bitIndex < 32 && (value & (1 << bitIndex)) != 0;

    // —— 修改位 ——

    /// <summary>设置/清除字节中某一位；bitIndex 越界返回原值。</summary>
    public static byte SetBit(byte value, int bitIndex, bool on)
        => bitIndex < 0 || bitIndex > 7
            ? value
            : on ? (byte)(value | (1 << bitIndex)) : (byte)(value & ~(1 << bitIndex));

    /// <summary>翻转字节中某一位；bitIndex 越界返回原值。</summary>
    public static byte ToggleBit(byte value, int bitIndex)
        => bitIndex < 0 || bitIndex > 7 ? value : (byte)(value ^ (1 << bitIndex));

    // —— 拆分与组合 ——

    /// <summary>展开为位数组（数组下标 0 = bit0 最低位）。</summary>
    public static bool[] ToBits(byte value)
        => Enumerable.Range(0, 8).Select(i => (value & (1 << i)) != 0).ToArray();

    /// <summary>展开为位数组（数组下标 0 = bit0 最低位，共 16 位）。</summary>
    public static bool[] ToBits(ushort value)
        => Enumerable.Range(0, 16).Select(i => (value & (1 << i)) != 0).ToArray();

    /// <summary>由位数组合成字节（下标 0 → bit0；超出 8 位忽略，不足补 0）。</summary>
    public static byte FromBits(params bool[]? bits)
    {
        byte value = 0;
        if (bits is null)
            return value;
        for (var i = 0; i < Math.Min(bits.Length, 8); i++)
            if (bits[i])
                value |= (byte)(1 << i);
        return value;
    }

    // —— 字节序辅助 ——

    /// <summary>取 16 位字的高字节。</summary>
    public static byte GetHighByte(int word) => (byte)((word >> 8) & 0xFF);

    /// <summary>取 16 位字的低字节。</summary>
    public static byte GetLowByte(int word) => (byte)(word & 0xFF);

    // —— 显示与描述 ——

    /// <summary>位串显示（MSB→LSB，即 bit7..bit0，可直接打日志）。</summary>
    public static string ToBitString(byte value) => Convert.ToString(value, 2).PadLeft(8, '0');

    /// <summary>位串显示（MSB→LSB，bit15..bit0）。</summary>
    public static string ToBitString(ushort value) => Convert.ToString(value, 2).PadLeft(16, '0');

    /// <summary>
    /// 按位映射表解析状态描述（如变频器状态字：bit0=运行 bit1=故障 bit2=正转…）。
    /// 返回所有置位对应的描述文本。
    /// </summary>
    public static IReadOnlyList<string> Describe(byte status, params (int BitIndex, string OnText)[] flags)
    {
        // 手写循环替代 LINQ（轮询周期高频调用：省去委托/迭代器/中间集合分配）
        var result = new List<string>(flags?.Length ?? 0);
        if (flags is null)
            return result;
        foreach (var f in flags)
            if (GetBit(status, f.BitIndex))
                result.Add(f.OnText);
        return result;
    }
}
}
