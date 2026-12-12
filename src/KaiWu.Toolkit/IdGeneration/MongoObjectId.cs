using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using KaiWu.Toolkit.Helpers;

namespace KaiWu.Toolkit.IdGeneration
{
/// <summary>
/// MongoDB ObjectId 生成器（12 字节：4 字节 Unix 秒时间戳 | 5 字节进程随机种子 | 3 字节自增计数器），
/// 与 MongoDB 官方 ObjectId 二进制布局兼容，可 24 位小写十六进制字符串互转。
/// <para>
/// 唯一性保证：同一进程内同一秒由 <see cref="Interlocked"/> 自增计数器串行保证（每秒上限 16,777,216 个）；
/// 跨进程由 5 字节随机种子（约 2^40 空间）区分，进程启动时一次性生成，冲突概率可忽略。
/// ID 随时间自然有序，可直接按字节序比较排序。</para>
/// <para>线程安全：所有静态/实例方法可并发调用。</para>
/// </summary>
[DebuggerDisplay("{ToHexString()}")]
public readonly struct MongoObjectId : IEquatable<MongoObjectId>, IComparable<MongoObjectId>
{
    /// <summary>字节总长度（12 字节）。</summary>
    public const int ByteLength = 12;

    /// <summary>字符串（十六进制）长度（24 字符）。</summary>
    public const int HexLength = 24;

    private static readonly byte[] ProcessSeed = CreateProcessSeed();
    private static int _counter = CreateCounterStart();

    // 12 字节：[0..3] 时间戳（大端 Unix 秒）、[4..8] 进程种子、[9..11] 计数器（大端）。
    private readonly byte _b0, _b1, _b2, _b3, _b4, _b5, _b6, _b7, _b8, _b9, _b10, _b11;

    /// <summary>
    /// 用 12 字节构造 ObjectId（与 MongoDB 官方布局一致：时间戳 + 进程标识 + 计数器）。
    /// </summary>
    /// <param name="value">12 字节数组；<see cref="FromByteArray(byte[])"/> 的等价构造入口。</param>
    public MongoObjectId(byte[] value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        if (value.Length != ByteLength)
            throw new ArgumentException($"ObjectId 必须为 {ByteLength} 字节，实际为 {value.Length} 字节。", nameof(value));
        _b0 = value[0]; _b1 = value[1]; _b2 = value[2]; _b3 = value[3];
        _b4 = value[4]; _b5 = value[5]; _b6 = value[6]; _b7 = value[7]; _b8 = value[8];
        _b9 = value[9]; _b10 = value[10]; _b11 = value[11];
    }

    private MongoObjectId(int timestampSeconds, byte[] seed, int counter)
    {
        _b0 = (byte)(timestampSeconds >> 24);
        _b1 = (byte)(timestampSeconds >> 16);
        _b2 = (byte)(timestampSeconds >> 8);
        _b3 = (byte)timestampSeconds;
        _b4 = seed[0]; _b5 = seed[1]; _b6 = seed[2]; _b7 = seed[3]; _b8 = seed[4];
        _b9 = (byte)(counter >> 16);
        _b10 = (byte)(counter >> 8);
        _b11 = (byte)counter;
    }

    /// <summary>生成新的 ObjectId（当前时间 + 进程种子 + 全局自增计数器）。</summary>
    public static MongoObjectId New()
    {
        int timestampSeconds = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        int counter = Interlocked.Increment(ref _counter) & 0x00FFFFFF;
        return new MongoObjectId(timestampSeconds, ProcessSeed, counter);
    }

    /// <summary>
    /// 以指定时间戳生成 ObjectId（时间取 UTC 秒，进程种子与计数器沿用当前进程状态）。
    /// 适用于历史数据回填主键——按业务时间生成时序合理的 ID；两次调用即使时间相同也不会重复（计数器递增）。
    /// </summary>
    /// <param name="timestamp">业务时间；Kind 为 Unspecified/Local 时按本地时间换算 Unix 秒，Utc 直接换算。</param>
    public static MongoObjectId FromTimestamp(DateTime timestamp)
    {
        int timestampSeconds = (int)new DateTimeOffset(timestamp).ToUnixTimeSeconds();
        int counter = Interlocked.Increment(ref _counter) & 0x00FFFFFF;
        return new MongoObjectId(timestampSeconds, ProcessSeed, counter);
    }

    /// <summary>从 12 字节数组解析。</summary>
    public static MongoObjectId FromByteArray(byte[] value) => new MongoObjectId(value);

    /// <summary>从 24 位十六进制字符串解析（大小写均可）；null 抛 <see cref="ArgumentNullException"/>，
    /// 格式非法时抛 <see cref="FormatException"/>。</summary>
    public static MongoObjectId Parse(string hex)
    {
        if (hex is null) throw new ArgumentNullException(nameof(hex));
        if (!TryParse(hex, out var value))
            throw new FormatException($"ObjectId 字符串必须为 {HexLength} 位十六进制字符。");
        return value;
    }

    /// <summary>Try 语义解析 24 位十六进制字符串；null/长度不对/含非十六进制字符均返回 false，不抛异常。</summary>
    public static bool TryParse(string? hex, out MongoObjectId value)
    {
        value = default;
        if (hex is null || hex.Length != HexLength)
            return false;
        for (int i = 0; i < HexLength; i++)
        {
            char c = hex[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }
        try
        {
            value = new MongoObjectId(CryptoCompat.FromHex(hex));
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>创建时间（UTC；由首 4 字节时间戳还原，精度为秒）。时间戳按无符号拼装，2038 年之后仍正确。</summary>
    public DateTime Timestamp
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            // 无符号拼装：int 有符号拼装在首字节 ≥0x80（2038-01 后）时会符号扩展为负秒数
            long seconds = ((long)_b0 << 24) | ((long)_b1 << 16) | ((long)_b2 << 8) | _b3;
            return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        }
    }

    /// <summary>是否为全零的默认值。</summary>
    public bool IsEmpty
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return _b0 == 0 && _b1 == 0 && _b2 == 0 && _b3 == 0
                && _b4 == 0 && _b5 == 0 && _b6 == 0 && _b7 == 0 && _b8 == 0
                && _b9 == 0 && _b10 == 0 && _b11 == 0;
        }
    }

    /// <summary>复制为 12 字节数组（副本，修改不影响本结构）。</summary>
    public byte[] ToByteArray()
    {
        var bytes = new byte[ByteLength];
        bytes[0] = _b0; bytes[1] = _b1; bytes[2] = _b2; bytes[3] = _b3;
        bytes[4] = _b4; bytes[5] = _b5; bytes[6] = _b6; bytes[7] = _b7; bytes[8] = _b8;
        bytes[9] = _b9; bytes[10] = _b10; bytes[11] = _b11;
        return bytes;
    }

    /// <summary>24 位小写十六进制字符串（与 MongoDB shell 展示格式一致）。</summary>
    public string ToHexString() => CryptoCompat.ToHexLower(ToByteArray());

    /// <summary>返回 24 位小写十六进制字符串。</summary>
    public override string ToString() => ToHexString();

    /// <summary>按字节序比较（时间戳在高位，等效于按创建时间近似排序）。</summary>
    public int CompareTo(MongoObjectId other)
    {
        byte[] a = ToByteArray();
        byte[] b = other.ToByteArray();
        for (int i = 0; i < ByteLength; i++)
        {
            int cmp = a[i].CompareTo(b[i]);
            if (cmp != 0) return cmp;
        }
        return 0;
    }

    /// <inheritdoc/>
    public bool Equals(MongoObjectId other) => CompareTo(other) == 0;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is MongoObjectId other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        int hash = 17;
        hash = (hash * 31) + _b0; hash = (hash * 31) + _b3; hash = (hash * 31) + _b7;
        hash = (hash * 31) + _b9; hash = (hash * 31) + _b10; hash = (hash * 31) + _b11;
        return hash;
    }

    /// <summary>相等比较（12 字节全等）。</summary>
    public static bool operator ==(MongoObjectId left, MongoObjectId right) => left.Equals(right);

    /// <summary>不等比较。</summary>
    public static bool operator !=(MongoObjectId left, MongoObjectId right) => !left.Equals(right);

    /// <summary>小于（按字节序，即创建时间先后）。</summary>
    public static bool operator <(MongoObjectId left, MongoObjectId right) => left.CompareTo(right) < 0;

    /// <summary>大于。</summary>
    public static bool operator >(MongoObjectId left, MongoObjectId right) => left.CompareTo(right) > 0;

    private static byte[] CreateProcessSeed()
    {
        // 5 字节进程随机种子（进程生命周期内固定）；RandomNumberGenerator 足够随机，冲突概率约 2^-40。
        byte[] seed = CryptoCompat.RandomBytes(5);
        return seed;
    }

    private static int CreateCounterStart()
    {
        // 计数器随机起点（MongoDB 官方同款做法）：进一步降低多进程计数器初值相同的巧合概率。
        byte[] seed = CryptoCompat.RandomBytes(3);
        return (seed[0] << 16) | (seed[1] << 8) | seed[2];
    }
}
}
