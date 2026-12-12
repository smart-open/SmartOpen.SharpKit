using System;
using System.Diagnostics;
using System.Threading;

namespace KaiWu.Toolkit.IdGeneration
{
/// <summary>时钟回拨处理策略（供 <see cref="SnowflakeIdGenerator"/> 与 <see cref="TimestampCounterIdGenerator"/> 使用）。</summary>
public enum ClockRollbackStrategy
{
    /// <summary>
    /// 等待时钟追上（默认）：回拨幅度 ≤ <see cref="SnowflakeIdGenerator.MaxBackwardMilliseconds"/> 时自旋等待真实时钟追上上次发号时间；
    /// 超过容忍上限则 <see cref="SnowflakeIdGenerator.NextId"/> 抛异常 / <see cref="SnowflakeIdGenerator.TryNextId"/> 返回 false；
    /// 特例：等待期间检测到**时钟冻结**（等待已超容忍上限而时钟仍停在当前毫秒）时借用下一毫秒兜底，避免无界自旋——
    /// 该形态下 ID 时间戳可能短暂超前真实时钟（同 <see cref="BorrowFuture"/> 的代价，恢复后自愈），但不重复、不阻塞。
    /// </summary>
    WaitForCatchUp = 0,

    /// <summary>
    /// 借用未来时间戳：发生回拨时沿用上次发号时间戳继续发号（必要时顺延毫秒），绝不重复、绝不阻塞；
    /// 代价是回拨期间的 ID 时间戳短暂超前真实时钟（恢复后自愈）。
    /// </summary>
    BorrowFuture = 1
}

/// <summary>
/// 雪花算法 ID 生成器（64 位：1 符号位 | 41 位毫秒时间戳 | 5 位数据中心 | 5 位机器 | 12 位序列号）。
/// <para>
/// 唯一性保证：同一实例内通过实例锁串行发号（不依赖 Interlocked）——同毫秒内序列号单调递增（上限 4096/ms），
/// 序列耗尽自动顺延到下一毫秒；多机器之间靠 WorkerId/DataCenterId 区分（同集群必须保证两者组合不重复）。
/// 时间回拨：小回拨（≤ <see cref="MaxBackwardMilliseconds"/>）自旋等待时钟追上；大回拨按
/// <see cref="ClockRollbackStrategy"/> 抛异常 / 借用未来时间戳，任何情况下都不会发出重复 ID。</para>
/// <para>线程安全：实例方法可多线程/多任务并发调用；41 位时间戳自 <see cref="EpochMilliseconds"/> 起算，可用约 69 年。</para>
/// </summary>
public sealed class SnowflakeIdGenerator
{
    /// <summary>默认纪元：Twitter 雪花算法起始时间 2010-11-04T01:42:54.657Z（UTC 毫秒）。</summary>
    public const long TwitterEpochMilliseconds = 1288834974657L;

    /// <summary>时间戳位数（毫秒，相对纪元）。</summary>
    public const int TimestampBits = 41;

    /// <summary>数据中心位数（0~31）。</summary>
    public const int DataCenterBits = 5;

    /// <summary>机器位数（0~31）。</summary>
    public const int WorkerBits = 5;

    /// <summary>序列号位数（单毫秒发号上限 4096）。</summary>
    public const int SequenceBits = 12;

    /// <summary>WorkerId 上限（含）。</summary>
    public const int WorkerIdMax = (1 << WorkerBits) - 1;

    /// <summary>DataCenterId 上限（含）。</summary>
    public const int DataCenterIdMax = (1 << DataCenterBits) - 1;

    /// <summary>时间戳左移位数 = 数据中心 + 机器 + 序列。</summary>
    public const int TimestampShift = DataCenterBits + WorkerBits + SequenceBits;

    private const long SequenceMask = (1L << SequenceBits) - 1;
    private const long TimestampMax = (1L << TimestampBits) - 1;

    private readonly object _lock = new object();
    private readonly long _epochMilliseconds;
    private readonly Func<long> _clockUtcMilliseconds;
    private readonly ClockRollbackStrategy _strategy;
    private readonly int _maxBackwardMilliseconds;

    private long _lastTimestamp = -1L;
    private long _sequence;

    /// <summary>
    /// 构造雪花算法生成器。
    /// </summary>
    /// <param name="workerId">机器 ID（0~31）；同一集群内必须与 <paramref name="dataCenterId"/> 组合唯一。</param>
    /// <param name="dataCenterId">数据中心 ID（0~31）。</param>
    /// <param name="epochMilliseconds">自定义纪元（UTC 毫秒）；缺省为 Twitter 纪元。改用自定义纪元后，
    /// <see cref="ExtractTimestamp(long,long)"/> 须传同一纪元值。必须早于当前时间。</param>
    /// <param name="strategy">时钟回拨处理策略，默认 <see cref="ClockRollbackStrategy.WaitForCatchUp"/>。</param>
    /// <param name="maxBackwardMilliseconds">等待策略下的回拨容忍上限（毫秒），默认 2000；超出即视为故障（NTP 大幅校时/手动改时钟）。</param>
    /// <param name="utcNowMilliseconds">UTC 毫秒时钟函数（缺省取系统真实时钟）；
    /// 仅建议单元测试注入模拟时钟使用，生产环境保持 null。</param>
    public SnowflakeIdGenerator(int workerId = 0, int dataCenterId = 0,
        long epochMilliseconds = TwitterEpochMilliseconds,
        ClockRollbackStrategy strategy = ClockRollbackStrategy.WaitForCatchUp,
        int maxBackwardMilliseconds = 2000,
        Func<long>? utcNowMilliseconds = null)
    {
        if (workerId < 0 || workerId > WorkerIdMax)
            throw new ArgumentOutOfRangeException(nameof(workerId), workerId, $"机器 ID 必须在 0~{WorkerIdMax} 之间。");
        if (dataCenterId < 0 || dataCenterId > DataCenterIdMax)
            throw new ArgumentOutOfRangeException(nameof(dataCenterId), dataCenterId, $"数据中心 ID 必须在 0~{DataCenterIdMax} 之间。");
        if (maxBackwardMilliseconds < 1)
            throw new ArgumentOutOfRangeException(nameof(maxBackwardMilliseconds), maxBackwardMilliseconds, "回拨容忍上限必须大于 0 毫秒。");

        long now = utcNowMilliseconds?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (epochMilliseconds >= now)
            throw new ArgumentOutOfRangeException(nameof(epochMilliseconds), epochMilliseconds, "纪元必须早于当前时间。");

        _epochMilliseconds = epochMilliseconds;
        _strategy = strategy;
        _maxBackwardMilliseconds = maxBackwardMilliseconds;
        _clockUtcMilliseconds = utcNowMilliseconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        WorkerId = workerId;
        DataCenterId = dataCenterId;
        EpochMilliseconds = epochMilliseconds;
    }

    /// <summary>机器 ID。</summary>
    public int WorkerId { get; }

    /// <summary>数据中心 ID。</summary>
    public int DataCenterId { get; }

    /// <summary>发号纪元（UTC 毫秒）。</summary>
    public long EpochMilliseconds { get; }

    /// <summary>时钟回拨处理策略。</summary>
    public ClockRollbackStrategy Strategy => _strategy;

    /// <summary>等待策略下的回拨容忍上限（毫秒）。</summary>
    public int MaxBackwardMilliseconds => _maxBackwardMilliseconds;

    /// <summary>
    /// 生成下一个 ID（线程安全）。时钟大幅回拨且策略为 <see cref="ClockRollbackStrategy.WaitForCatchUp"/> 时抛
    /// <see cref="InvalidOperationException"/>；自纪元起超过 41 位时间戳可表示范围（约 69 年后）抛
    /// <see cref="OverflowException"/>。需要非抛语义请用 <see cref="TryNextId(out long)"/> 或
    /// <see cref="ClockRollbackStrategy.BorrowFuture"/>。
    /// </summary>
    public long NextId()
    {
        if (!TryNextCore(out long id, out long backward, out bool timestampOverflow))
        {
            if (timestampOverflow)
                throw new OverflowException(
                    $"时钟早于发号纪元，或自纪元起已超过 {TimestampBits} 位时间戳可表示范围（约 69 年），无法继续发号。请检查系统时钟是否被回拨到纪元之前。");
            throw new InvalidOperationException(
                $"检测到时钟回拨 {backward} 毫秒，超过容忍上限 {_maxBackwardMilliseconds} 毫秒，本次拒绝发号。" +
                "请先校准系统时钟；若业务允许短暂超前，可改用 ClockRollbackStrategy.BorrowFuture 策略。");
        }
        return id;
    }

    /// <summary>
    /// Try 语义生成下一个 ID（线程安全，不抛异常）。回拨超过容忍上限、或时间戳超出可表示范围时返回 false。
    /// </summary>
    public bool TryNextId(out long id) => TryNextCore(out id, out _, out _);

    /// <summary>从 ID 中还原发号时间（UTC 毫秒）。仅适用本类默认位布局。</summary>
    /// <param name="id">雪花 ID。</param>
    /// <param name="epochMilliseconds">与生成器一致的纪元（缺省 Twitter 纪元）。</param>
    public static long ExtractTimestamp(long id, long epochMilliseconds = TwitterEpochMilliseconds)
        => (id >> TimestampShift) + epochMilliseconds;

    /// <summary>从 ID 中提取数据中心 ID。仅适用本类默认位布局。</summary>
    public static int ExtractDataCenterId(long id) => (int)((id >> (WorkerBits + SequenceBits)) & DataCenterIdMax);

    /// <summary>从 ID 中提取机器 ID。仅适用本类默认位布局。</summary>
    public static int ExtractWorkerId(long id) => (int)((id >> SequenceBits) & WorkerIdMax);

    /// <summary>从 ID 中提取毫秒内序列号。仅适用本类默认位布局。</summary>
    public static int ExtractSequence(long id) => (int)(id & SequenceMask);

    private bool TryNextCore(out long id, out long backwardMilliseconds, out bool timestampOverflow)
    {
        id = 0;
        backwardMilliseconds = 0;
        timestampOverflow = false;
        lock (_lock)
        {
            long now = _clockUtcMilliseconds();

            // 时钟回拨处理：任何分支都不复用"已消费"的序列号组合，保证无重复。
            if (now < _lastTimestamp)
            {
                backwardMilliseconds = _lastTimestamp - now;
                if (_strategy == ClockRollbackStrategy.WaitForCatchUp)
                {
                    if (backwardMilliseconds > _maxBackwardMilliseconds)
                        return false; // fail-fast，拒绝发号

                    // 小回拨：等待真实时钟追上上次发号时间（等待时长受容忍上限约束，防止时钟持续回拨时无界自旋）。
                    // 用 Stopwatch 计时（long 毫秒）：Environment.TickCount 为 int，进程运行约 24.9 天回绕后差值变负、超时判定失真
                    var waitWatch = Stopwatch.StartNew();
                    while (now < _lastTimestamp)
                    {
                        Thread.Sleep(1);
                        now = _clockUtcMilliseconds();
                        if (now < _lastTimestamp && waitWatch.ElapsedMilliseconds > _maxBackwardMilliseconds)
                            return false; // 等待期间时钟仍未追上且已超容忍上限，拒绝发号
                    }
                }
                else
                {
                    // 借用未来时间戳：沿用上次发号时间继续，时间戳短暂超前真实时钟，恢复后自愈。
                    now = _lastTimestamp;
                }
            }

            if (now == _lastTimestamp)
            {
                // 同毫秒内序列号递增；4096 耗尽则顺延到下一毫秒（等待或借用）。
                _sequence = (_sequence + 1) & SequenceMask;
                if (_sequence == 0)
                {
                    if (_strategy == ClockRollbackStrategy.BorrowFuture)
                        now = _lastTimestamp + 1;
                    else
                        now = WaitForNextTimestamp(now);
                }
            }
            else
            {
                _sequence = 0;
            }

            long elapsed = now - _epochMilliseconds;
            if (elapsed < 0 || elapsed > TimestampMax)
            {
                // 时钟早于纪元（负 elapsed，左移后为负 ID）或超出 41 位时间戳范围均拒绝发号
                timestampOverflow = true;
                return false;
            }

            _lastTimestamp = now;
            id = (elapsed << TimestampShift)
                 | ((long)DataCenterId << (WorkerBits + SequenceBits))
                 | ((long)WorkerId << SequenceBits)
                 | _sequence;
            return true;
        }
    }

    /// <summary>自旋等待时钟前进到严格大于指定毫秒（等待策略专用；借用策略不会走到这里）。</summary>
    private long WaitForNextTimestamp(long current)
    {
        long now = _clockUtcMilliseconds();
        var waitWatch = Stopwatch.StartNew(); // Stopwatch 计时：避免 Environment.TickCount（int，约 24.9 天回绕）差值失真
        while (now <= current)
        {
            Thread.Sleep(1);
            now = _clockUtcMilliseconds();
            if (now <= current && waitWatch.ElapsedMilliseconds > _maxBackwardMilliseconds)
                return current + 1; // 时钟冻结/持续回拨：借用下一毫秒时间戳兜底，避免无界自旋（仍保持单调，不重复）
        }
        return now;
    }
}
}
