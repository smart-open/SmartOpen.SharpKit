using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace KaiWu.Toolkit.PLC
{
/// <summary>PLC 数据尺寸（枚举值即字节数）。</summary>
public enum PlcDataSize
{
    Bit = 0,
    Byte = 1,
    Word = 2,
    DWord = 4
}

/// <summary>解析后的 PLC 地址。</summary>
public sealed class PlcAddress
{
    /// <summary>创建解析结果。</summary>
    /// <param name="area">存储区（大写）：DB1 / M / V / I / Q / T / C / D / X / Y 等。</param>
    /// <param name="byteOffset">字节偏移。</param>
    /// <param name="bitIndex">位索引（位地址 0-7；字/字节地址为 null）。</param>
    /// <param name="size">数据尺寸。</param>
    public PlcAddress(string area, int byteOffset, int? bitIndex, PlcDataSize size)
    {
        Area = area;
        ByteOffset = byteOffset;
        BitIndex = bitIndex;
        Size = size;
    }

    /// <summary>存储区（大写）：DB1 / M / V / I / Q / T / C / D / X / Y 等。</summary>
    public string Area { get; }

    /// <summary>字节偏移。</summary>
    public int ByteOffset { get; }

    /// <summary>位索引（位地址 0-7；字/字节地址为 null）。</summary>
    public int? BitIndex { get; }

    /// <summary>数据尺寸。</summary>
    public PlcDataSize Size { get; }

    /// <summary>该地址占用的字节数（位地址按 1 字节计）。</summary>
    public int ByteLength => Size == PlcDataSize.Bit ? 1 : (int)Size;

    /// <inheritdoc />
    public override string ToString()
        => BitIndex is int bit ? $"{Area}{ByteOffset}.{bit}" : $"{Area}{ByteOffset}";
}

/// <summary>
/// PLC 字符串地址解析器（S7 风格 + 三菱风格通用）：
/// <list type="bullet">
/// <item>S7 DB 块：DB1.DBX2.3（位）/ DB1.DBB4（字节）/ DB1.DBW6（字）/ DB1.DBD8（双字）</item>
/// <item>大小端后缀式：VB20 / VW20 / VD20、IB / IW / ID、MB / MW / MD（M10.0 直接带位号）</item>
/// <item>三菱：D100（字）/ D100.3（位）/ X0 / Y0（位软元件，八进制寻址——8/9 非法，编号按八进制换算为十进制偏移）</item>
/// <item>T5 / C10（定时器/计数器，按字）</item>
/// </list>
/// bit0 = 最低位，与 <see cref="PlcStatusParser"/> 约定一致。DB 开头的地址必须写完整 DB 块形式
/// （裸 "DB5"、"DBW10" 均非法，须写 DB5.DBW10），避免歧义。
/// </summary>
public static class PlcAddressParser
{
    // [0-9] 而非 \d：\d 匹配 Unicode 数字（如阿拉伯-印度数字），int.TryParse 在多数文化下拒绝或 FormatException
    private static readonly Regex DbPattern = new Regex(@"^(DB[0-9]+)\.DB([BXWD])([0-9]+)(?:\.([0-9]))?$", RegexOptions.Compiled);
    private static readonly Regex GenericPattern = new Regex(@"^([A-Z]{1,4}?)([BWD]?)([0-9]+)(?:\.([0-9]))?$", RegexOptions.Compiled);

    /// <summary>解析地址字符串；非法格式返回 false（不抛异常，超长数字串同样按非法处理）。</summary>
    public static bool TryParse(string? address, out PlcAddress? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(address))
            return false;

        var s = address!.Trim().ToUpperInvariant(); // C# 8 流分析无法从 IsNullOrWhiteSpace 传播非空

        // 1. S7 DB 块格式
        var db = DbPattern.Match(s);
        if (db.Success)
        {
            if (!int.TryParse(db.Groups[1].Value.Substring(2), out var dbNumber) || dbNumber > 65535)
                return false; // DB 编号非法/超上限（S7 实际最大 65535），防 "DB99999999999" 之类通过

            if (!TryMapSize(db.Groups[2].Value, out var size))
                return false;

            if (!int.TryParse(db.Groups[3].Value, out var offset))
                return false; // 超出 int 范围的偏移 → 非法
            if (size == PlcDataSize.Bit)
            {
                if (!db.Groups[4].Success)
                    return false; // DBX 必须带位号
                if (!int.TryParse(db.Groups[4].Value, out var bit) || bit > 7)
                    return false;
                parsed = new PlcAddress(db.Groups[1].Value, offset, bit, PlcDataSize.Bit);
                return true;
            }

            if (db.Groups[4].Success)
                return false; // 字/字节地址不带位号
            parsed = new PlcAddress(db.Groups[1].Value, offset, null, size);
            return true;
        }

        // 2. 通用格式：前缀 [尺寸字母] 偏移 [.位号]
        var m = GenericPattern.Match(s);
        if (!m.Success)
            return false;

        var area = m.Groups[1].Value;
        var sizeLetter = m.Groups[2].Value;
        var bitIndex = m.Groups[4].Success && int.TryParse(m.Groups[4].Value, out var bi) ? bi : -1;

        if (bitIndex > 7)
            return false; // 位号 0-7
        if (area == "D" && sizeLetter == "B")
            return false; // 裸 "DB5"（前缀 D + 尺寸字母 B）是 DB 块编号，必须写 DB5.DBx 形式
        if (area.StartsWith("DB", StringComparison.Ordinal))
            return false; // "DBW10"/"DBD8" 同理，必须写完整 DB 块形式

        PlcDataSize resolved;
        long byteOffset = 0; // 各分支内赋值；未赋值路径一律提前 return false
        if (bitIndex >= 0)
        {
            if (sizeLetter != string.Empty)
                return false; // 尺寸字母与位号混用（如 MB10.0）非法
            if (area == "X" || area == "Y")
                return false; // 三菱 X/Y 位软元件不允许带位号（如 X10.3），且此分支按十进制解析会与八进制语义混淆
            resolved = PlcDataSize.Bit;
            if (!long.TryParse(m.Groups[3].Value, out byteOffset))
                return false; // 超出 long 范围的偏移 → 非法
            if (byteOffset > int.MaxValue)
                return false; // 防静默回绕成错误偏移（与 X/Y 路径守卫一致）
        }
        else if (area == "X" || area == "Y")
        {
            if (sizeLetter != string.Empty)
                return false; // X/Y 是位软元件，不携带尺寸字母（如 XB10 非法）
            // 三菱 X/Y 为八进制软元件编号：数字位不允许 8/9，编号按八进制换算成十进制偏移
            if (m.Groups[3].Value.Any(c => c >= '8'))
                return false;
            try
            {
                byteOffset = Convert.ToInt64(m.Groups[3].Value, 8);
            }
            catch (OverflowException)
            {
                return false;
            }
            if (byteOffset > int.MaxValue)
                return false;
            resolved = PlcDataSize.Bit;
        }
        else if (sizeLetter != string.Empty)
        {
            if (!TryMapSize(sizeLetter, out resolved))
                return false;
        }
        else
        {
            resolved = area == "D" || area == "T" || area == "C"
                ? PlcDataSize.Word // 三菱 D 寄存器 / 定时器 / 计数器默认按字
                : PlcDataSize.Byte;
        }

        // 非 X/Y 位软元件路径：偏移按十进制解析（X/Y 已按八进制换算）
        if (bitIndex < 0 && area != "X" && area != "Y")
        {
            if (!int.TryParse(m.Groups[3].Value, out var parsedOffset))
                return false; // 超出 int 范围的偏移 → 非法
            byteOffset = parsedOffset;
        }

        parsed = new PlcAddress(area, (int)byteOffset, bitIndex >= 0 ? (int?)bitIndex : null, resolved);
        return true;
    }

    private static bool TryMapSize(string code, out PlcDataSize size)
    {
        switch (code)
        {
            case "X":
                size = PlcDataSize.Bit;
                return true;
            case "B":
                size = PlcDataSize.Byte;
                return true;
            case "W":
                size = PlcDataSize.Word;
                return true;
            case "D":
                size = PlcDataSize.DWord;
                return true;
            default:
                size = default;
                return false;
        }
    }
}
}
