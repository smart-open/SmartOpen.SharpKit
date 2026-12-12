using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using KaiWu.Toolkit.IdGeneration;

namespace KaiWu.Toolkit.Tests
{
public class IdGenerationTests
{
    private const long TwitterEpoch = SnowflakeIdGenerator.TwitterEpochMilliseconds;

    /// <summary>冻结/可设置的模拟时钟（UTC 毫秒）；回拨测试用，单线程测试专用。</summary>
    private static Func<long> FrozenClock(long start, out Action<long> set)
    {
        long now = start;
        set = value => now = value;
        return () => now;
    }

    /// <summary>受控模拟时钟：autoAdvance=false 时值固定，true 时每次取值前进 step 毫秒（模拟"等待后时钟追上"）。</summary>
    private static Func<long> ControlledClock(long start, long step, out Action<bool> setAutoAdvance, out Action<long> set)
    {
        long now = start;
        bool advance = false;
        setAutoAdvance = value => advance = value;
        set = value => now = value;
        return () => { if (advance) now += step; return now; };
    }

    #region SnowflakeIdGenerator

    [Fact]
    public void Snowflake_StructureExtraction_RoundTrip()
    {
        var clock = FrozenClock(TwitterEpoch + 10_000, out _);
        var gen = new SnowflakeIdGenerator(workerId: 13, dataCenterId: 5, utcNowMilliseconds: clock);

        long id = gen.NextId();

        Assert.Equal(TwitterEpoch + 10_000, SnowflakeIdGenerator.ExtractTimestamp(id));
        Assert.Equal(5, SnowflakeIdGenerator.ExtractDataCenterId(id));
        Assert.Equal(13, SnowflakeIdGenerator.ExtractWorkerId(id));
        Assert.Equal(0, SnowflakeIdGenerator.ExtractSequence(id));
        Assert.True(id > 0);
    }

    [Fact]
    public void Snowflake_SingleThread_StrictlyIncreasing_NoDuplicates()
    {
        var clock = FrozenClock(TwitterEpoch + 10_000, out _);
        var gen = new SnowflakeIdGenerator(utcNowMilliseconds: clock);

        long previous = 0;
        for (var i = 0; i < 2000; i++) // 2000 < 单毫秒上限 4096，冻结时钟内即可完成
        {
            long id = gen.NextId();
            Assert.True(id > previous, $"第 {i} 个 ID 未严格递增");
            previous = id;
        }
    }

    [Fact]
    public void Snowflake_SequenceOverflow_AdvancesTimestamp()
    {
        var clock = FrozenClock(TwitterEpoch + 10_000, out _);
        // 借用策略下序列耗尽直接顺延下一毫秒，可确定性断言（等待策略依赖真实时钟前进）
        var gen = new SnowflakeIdGenerator(strategy: ClockRollbackStrategy.BorrowFuture, utcNowMilliseconds: clock);

        long firstTs = SnowflakeIdGenerator.ExtractTimestamp(gen.NextId());
        long lastIdOfThisMillisecond = 0;
        for (var i = 0; i < 4095; i++)
            lastIdOfThisMillisecond = gen.NextId(); // 累计 4096 个（序列 0~4095，含首个）

        Assert.Equal(firstTs, SnowflakeIdGenerator.ExtractTimestamp(lastIdOfThisMillisecond));
        Assert.Equal(firstTs + 1, SnowflakeIdGenerator.ExtractTimestamp(gen.NextId())); // 第 4097 个顺延
    }

    [Fact]
    public async Task Snowflake_ConcurrentGeneration_AllUnique()
    {
        var gen = new SnowflakeIdGenerator();
        var ids = new ConcurrentBag<long>();
        const int threads = 8, perThread = 2000;

        await Task.WhenAll(Enumerable.Range(0, threads).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < perThread; i++) ids.Add(gen.NextId());
        })));

        Assert.Equal(threads * perThread, ids.Count);
        Assert.Equal(threads * perThread, ids.Distinct().Count());
    }

    [Fact]
    public void Snowflake_RollbackWithinTolerance_WaitsAndContinues()
    {
        var clock = ControlledClock(TwitterEpoch + 10_000, 5, out var setAutoAdvance, out var setNow);
        var gen = new SnowflakeIdGenerator(maxBackwardMilliseconds: 100, utcNowMilliseconds: clock);

        long first = gen.NextId();
        long firstTs = SnowflakeIdGenerator.ExtractTimestamp(first);

        // 模拟回拨 30ms 后时钟自然走动：等待循环每次取值 +5ms，约 5 次迭代确定性追上
        setNow(firstTs - 30);
        setAutoAdvance(true);

        long second = gen.NextId();
        Assert.Equal(firstTs, SnowflakeIdGenerator.ExtractTimestamp(second)); // 追上后同毫秒续号
        Assert.True(second > first);
    }

    [Fact]
    public void Snowflake_RollbackBeyondTolerance_TryReturnsFalse_NextThrows()
    {
        var clock = FrozenClock(TwitterEpoch + 10_000, out var set);
        var gen = new SnowflakeIdGenerator(maxBackwardMilliseconds: 100, utcNowMilliseconds: clock);
        gen.NextId();

        set(TwitterEpoch + 10_000 - 500); // 回拨 500ms，远超 100ms 容忍上限
        Assert.False(gen.TryNextId(out long id));
        Assert.Equal(0, id);

        var ex = Assert.Throws<InvalidOperationException>(() => gen.NextId());
        Assert.Contains("回拨", ex.Message);
    }

    [Fact]
    public void Snowflake_WaitStrategy_ClockFrozenOnSequenceOverflow_BorrowsNextMillisecond()
    {
        // 回归锚定（等待策略冻结特例）：序列耗尽顺延毫秒时等待真实时钟前进，但时钟冻结且等待超容忍上限
        // → 按注释承诺"借用下一毫秒"兜底：不抛异常、不无界自旋、时间戳 = 首毫秒 + 1（可能短暂超前真实时钟）
        var clock = FrozenClock(TwitterEpoch + 10_000, out _);
        var gen = new SnowflakeIdGenerator(strategy: ClockRollbackStrategy.WaitForCatchUp,
            maxBackwardMilliseconds: 100, utcNowMilliseconds: clock);

        long firstTs = SnowflakeIdGenerator.ExtractTimestamp(gen.NextId());
        for (var i = 0; i < 4095; i++)
            gen.NextId(); // 累计 4096 个 = 单毫秒满额

        long next = gen.NextId(); // 冻结时钟下等待约 100ms 后兜底（确定性收敛，无重复）
        Assert.Equal(firstTs + 1, SnowflakeIdGenerator.ExtractTimestamp(next));
    }

    [Fact]
    public void Snowflake_RollbackWithBorrowFuture_NeverDuplicates_AlwaysIncreasing()
    {
        var clock = FrozenClock(TwitterEpoch + 10_000, out var set);
        var gen = new SnowflakeIdGenerator(strategy: ClockRollbackStrategy.BorrowFuture, utcNowMilliseconds: clock);

        long first = gen.NextId();
        set(TwitterEpoch + 10_000 - 5000); // 大幅回拨
        long previous = first;
        long borrowedTs = SnowflakeIdGenerator.ExtractTimestamp(first);
        for (var i = 0; i < 5000; i++) // 顺带跨过单毫秒 4096 上限（借用策略下时间戳会顺延毫秒）
        {
            long id = gen.NextId();
            Assert.True(id > previous);
            Assert.True(SnowflakeIdGenerator.ExtractTimestamp(id) >= borrowedTs); // 沿用（或顺延）借用时间戳
            previous = id;
        }
    }

    [Fact]
    public void Snowflake_InvalidConstructorArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SnowflakeIdGenerator(workerId: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SnowflakeIdGenerator(workerId: 32));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SnowflakeIdGenerator(dataCenterId: 32));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SnowflakeIdGenerator(maxBackwardMilliseconds: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SnowflakeIdGenerator(epochMilliseconds: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000));
    }

    #endregion

    #region TimestampCounterIdGenerator

    [Fact]
    public void TimestampCounter_LayoutExtraction_RoundTrip()
    {
        long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000;
        var clock = FrozenClock(start, out _);
        var gen = new TimestampCounterIdGenerator(utcNowMilliseconds: clock);

        long first = gen.NextId();
        Assert.Equal(start, TimestampCounterIdGenerator.ExtractTimestamp(first)); // 纪元默认 0 → 即 Unix 毫秒
        Assert.Equal(start, first >> TimestampCounterIdGenerator.TimestampShift);
        Assert.Equal(0, TimestampCounterIdGenerator.ExtractSequence(first));
        Assert.Equal(1, TimestampCounterIdGenerator.ExtractSequence(gen.NextId()));
    }

    [Fact]
    public void TimestampCounter_SingleThread_StrictlyIncreasing_NoDuplicates()
    {
        var clock = FrozenClock(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000, out _);
        var gen = new TimestampCounterIdGenerator(utcNowMilliseconds: clock);

        long previous = 0;
        for (var i = 0; i < 5000; i++)
        {
            long id = gen.NextId();
            Assert.True(id > previous);
            previous = id;
        }
    }

    [Fact]
    public void TimestampCounter_SequenceOverflow_AdvancesTimestamp()
    {
        var clock = FrozenClock(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000, out _);
        var gen = new TimestampCounterIdGenerator(strategy: ClockRollbackStrategy.BorrowFuture, utcNowMilliseconds: clock);

        long firstTs = TimestampCounterIdGenerator.ExtractTimestamp(gen.NextId());
        long lastId = 0;
        for (var i = 0; i < 1048575; i++)
            lastId = gen.NextId(); // 累计 1048576 个 = 单毫秒满额

        Assert.Equal(firstTs, TimestampCounterIdGenerator.ExtractTimestamp(lastId));
        Assert.Equal(firstTs + 1, TimestampCounterIdGenerator.ExtractTimestamp(gen.NextId()));
    }

    [Fact]
    public async Task TimestampCounter_ConcurrentGeneration_AllUnique()
    {
        var gen = new TimestampCounterIdGenerator();
        var ids = new ConcurrentBag<long>();
        const int threads = 8, perThread = 2000;

        await Task.WhenAll(Enumerable.Range(0, threads).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < perThread; i++) ids.Add(gen.NextId());
        })));

        Assert.Equal(threads * perThread, ids.Count);
        Assert.Equal(threads * perThread, ids.Distinct().Count());
    }

    [Fact]
    public void TimestampCounter_RollbackBeyondTolerance_TryFalse_Throws()
    {
        var clock = FrozenClock(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000, out var set);
        var gen = new TimestampCounterIdGenerator(maxBackwardMilliseconds: 100, utcNowMilliseconds: clock);
        gen.NextId();

        set(clock() - 500);
        Assert.False(gen.TryNextId(out _));
        Assert.Throws<InvalidOperationException>(() => gen.NextId());
    }

    [Fact]
    public void TimestampCounter_RollbackWithBorrowFuture_NeverDuplicates()
    {
        var clock = FrozenClock(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000, out var set);
        var gen = new TimestampCounterIdGenerator(strategy: ClockRollbackStrategy.BorrowFuture, utcNowMilliseconds: clock);

        long first = gen.NextId();
        long borrowedTs = TimestampCounterIdGenerator.ExtractTimestamp(first);
        set(borrowedTs - 5000);

        long previous = first;
        for (var i = 0; i < 1000; i++)
        {
            long id = gen.NextId();
            Assert.True(id > previous);
            Assert.Equal(borrowedTs, TimestampCounterIdGenerator.ExtractTimestamp(id));
            previous = id;
        }
    }

    [Fact]
    public void TimestampCounter_WaitStrategy_ClockFrozenOnSequenceOverflow_BorrowsNextMillisecond()
    {
        // 回归锚定：与雪花同构的等待策略冻结特例（借用下一毫秒兜底，见 WaitForCatchUp 枚举注释）
        var clock = FrozenClock(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000, out _);
        var gen = new TimestampCounterIdGenerator(strategy: ClockRollbackStrategy.WaitForCatchUp,
            maxBackwardMilliseconds: 100, utcNowMilliseconds: clock);

        long firstTs = TimestampCounterIdGenerator.ExtractTimestamp(gen.NextId());
        for (var i = 0; i < 1048575; i++)
            gen.NextId(); // 累计 1048576 个 = 单毫秒满额

        long next = gen.NextId();
        Assert.Equal(firstTs + 1, TimestampCounterIdGenerator.ExtractTimestamp(next));
    }

    [Fact]
    public void TimestampCounter_InvalidConstructorArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimestampCounterIdGenerator(maxBackwardMilliseconds: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TimestampCounterIdGenerator(epochMilliseconds: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000));
    }

    #endregion

    #region MongoObjectId

    [Fact]
    public void MongoObjectId_HexString_RoundTrip()
    {
        var id = MongoObjectId.New();
        string hex = id.ToHexString();

        Assert.Equal(24, hex.Length);
        Assert.Equal(hex, hex.ToLowerInvariant());

        var parsed = MongoObjectId.Parse(hex);
        Assert.Equal(hex, parsed.ToHexString());
        Assert.Equal(id, parsed);

        Assert.True(MongoObjectId.TryParse(hex.ToUpperInvariant(), out var upper));
        Assert.Equal(id, upper);
    }

    [Fact]
    public void MongoObjectId_TimestampBeyond2038_NoSignExtension()
    {
        // 回归锚定：首 4 字节时间戳按无符号拼装。0x90000000 秒 ≈ 2046 年——有符号 int 拼装会符号扩展为
        // 负秒数还原成 1970 前时间，与"MongoDB 官方二进制布局兼容"承诺相悖
        string hex = "90000000" + "0000000000000000";
        Assert.True(MongoObjectId.TryParse(hex, out var id));
        Assert.False(id.IsEmpty);

        DateTime created = id.Timestamp;
        Assert.True(created.Year > 2038, $"2038 后时间戳应正确还原，实际 {created:O}");
        Assert.Equal(0x90000000L, new DateTimeOffset(created, TimeSpan.Zero).ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]                                  // 长度不对
    [InlineData("507f1f77bcf86cd7994390110")]            // 25 位
    [InlineData("507f1f77bcf86cd79943901z")]             // 含非十六进制字符
    public void MongoObjectId_TryParse_InvalidInput_ReturnsFalse(string? hex)
    {
        Assert.False(MongoObjectId.TryParse(hex, out var value));
        Assert.True(value.IsEmpty);
        if (hex != null) Assert.Throws<FormatException>(() => MongoObjectId.Parse(hex));
    }

    [Fact]
    public void MongoObjectId_ByteArray_RoundTrip_AndValidation()
    {
        var id = MongoObjectId.New();
        byte[] bytes = id.ToByteArray();

        Assert.Equal(MongoObjectId.ByteLength, bytes.Length);
        Assert.Equal(id, MongoObjectId.FromByteArray(bytes));

        Assert.Throws<ArgumentNullException>(() => new MongoObjectId(null!));
        Assert.Throws<ArgumentException>(() => new MongoObjectId(new byte[11]));
        Assert.Throws<ArgumentException>(() => new MongoObjectId(new byte[13]));
    }

    [Fact]
    public void MongoObjectId_Timestamp_ReflectsCreationTime()
    {
        DateTime before = DateTime.UtcNow.AddSeconds(-1);
        var id = MongoObjectId.New();
        DateTime after = DateTime.UtcNow.AddSeconds(1);

        Assert.InRange(id.Timestamp, before, after);

        var backfilled = MongoObjectId.FromTimestamp(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), backfilled.Timestamp);
    }

    [Fact]
    public void MongoObjectId_SameSecondCalls_DistinctCounter_Ordering()
    {
        var a = MongoObjectId.New();
        var b = MongoObjectId.New();
        var c = MongoObjectId.New();

        Assert.NotEqual(a, b);
        Assert.NotEqual(b, c);
        Assert.True(a < b);
        Assert.True(b < c);
        Assert.Equal(0, a.CompareTo(a));
    }

    [Fact]
    public async Task MongoObjectId_ConcurrentGeneration_AllUnique()
    {
        var ids = new ConcurrentBag<MongoObjectId>();
        const int threads = 8, perThread = 2000;

        await Task.WhenAll(Enumerable.Range(0, threads).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < perThread; i++) ids.Add(MongoObjectId.New());
        })));

        Assert.Equal(threads * perThread, ids.Count);
        Assert.Equal(threads * perThread, ids.Select(x => x.ToHexString()).Distinct().Count());
    }

    #endregion

    #region UuidHelper

    [Fact]
    public void UuidHelper_NewUuidV7_RfcLayout_RoundTrip()
    {
        byte[] bytes = UuidHelper.NewUuidV7Bytes();

        Assert.Equal(16, bytes.Length);
        Assert.Equal(7, bytes[6] >> 4);          // 版本位 7
        Assert.Equal(2, bytes[8] >> 6);          // 变体位 10

        var guid = new Guid(bytes);
        Assert.Equal(bytes, guid.ToByteArray()); // 字节往返保真

        // 时间戳字段还原：前 6 字节大端 Unix 毫秒
        long ts = ((long)bytes[0] << 40) | ((long)bytes[1] << 32) | ((long)bytes[2] << 24)
                | ((long)bytes[3] << 16) | ((long)bytes[4] << 8) | bytes[5];
        Assert.InRange(ts, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000);
    }

    [Fact]
    public void UuidHelper_NewUuidV7_ConcurrentGeneration_AllUnique()
    {
        var ids = new ConcurrentBag<Guid>();
        const int threads = 8, perThread = 1000;

        Task.WaitAll(Enumerable.Range(0, threads).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < perThread; i++) ids.Add(UuidHelper.NewUuidV7());
        })).ToArray());

        Assert.Equal(threads * perThread, ids.Count);
        Assert.Equal(threads * perThread, ids.Distinct().Count());
    }

    [Fact]
    public void UuidHelper_NewSequentialGuid_TailCarriesTimestamp()
    {
        long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var guid = UuidHelper.NewSequentialGuid();
        long after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        byte[] bytes = guid.ToByteArray();
        long tail = ((long)bytes[10] << 40) | ((long)bytes[11] << 32) | ((long)bytes[12] << 24)
                  | ((long)bytes[13] << 16) | ((long)bytes[14] << 8) | bytes[15];
        Assert.InRange(tail, before, after);
        Assert.NotEqual(Guid.Empty, guid);
    }

    [Fact]
    public void UuidHelper_NewAndNewString_Parseable_Unique()
    {
        var guid = UuidHelper.New();
        Assert.NotEqual(Guid.Empty, guid);

        string compact = UuidHelper.NewString();
        Assert.Equal(32, compact.Length);
        Assert.Equal(compact, compact.ToLowerInvariant());
        Guid parsedCompact = Guid.ParseExact(compact, "N");
        Assert.Equal(compact, parsedCompact.ToString("N")); // 紧凑串 ↔ Guid 往返一致

        // 快速连发不重复（随机 + 时间双保险，抽验 1000）
        var seen = new ConcurrentBag<string>();
        Task.WaitAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 250; i++) seen.Add(UuidHelper.NewString());
        })).ToArray());
        Assert.Equal(1000, seen.Distinct().Count());
    }

    #endregion

    #region 时间戳超界回归（TimestampCounterIdGenerator）

    [Fact]
    public void TimestampCounter_NearTimestampOverflow_IdStaysPositive_TryNextIdReturnsFalse()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // 纪元设在“距 2^43 毫秒正数上限只剩 100 毫秒”处（历史 bug：44 位时间戳左移 20 位后占用符号位，ID 变负数）
        long epoch = now - ((1L << 43) - 100);
        long clock = now;
        var generator = new TimestampCounterIdGenerator(epochMilliseconds: epoch,
            utcNowMilliseconds: () => clock);

        Assert.True(generator.TryNextId(out long first));
        Assert.True(first > 0, "时间戳左移后的 ID 必须保持正数");

        // 时钟越过 2^43 正数上限：TryNextId 返回 false（不抛 OverflowException），NextId 抛 OverflowException
        clock += 200;
        Assert.False(generator.TryNextId(out long second));
        Assert.Equal(0, second);
        Assert.Throws<OverflowException>(() => generator.NextId());
    }

    #endregion
}
}
