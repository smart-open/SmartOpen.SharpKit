using System;
using System.Diagnostics;
using System.Threading;

namespace KaiWu.Toolkit.IdGeneration
{
/// <summary>
/// 时间戳 + 计数器 ID 生成器（64 位 long：44 位毫秒时间戳 | 20 位序列号）。
/// <para>
/// 与雪花算法的区别：去掉机器位，单机单实例极简设计——同毫秒内发号上限 1,048,576 个，时间戳直接使用
/// Unix 毫秒（纪元 1970-01-01，无需自定义纪元，<see cref="ExtractTimestamp"/> 还原即 Unix 时间）。
/// 唯一性保证：实例内锁串行发号，同毫秒序列号单调递增，耗尽自动顺延下一毫秒；
/// 时钟回拨处理与雪花算法一致（<see cref="ClockRollbackStrategy"/>），任何情况下不发出重复 ID。</para>
/// <para>线程安全：实例方法可多线程/多任务并发调用。跨机器部署无机器位保护——同一 ID 空间只允许一个实例使用。</para>
/// </summary>
public sealed class TimestampCounterIdGenerator
{
    /// <summary>序列号位数（单毫秒发号上限 2^20 = 1,048,576，实际序列号取值 0~1,048,575）。</summary>
    public const int SequenceBits = 20;

    /// <summary>时间戳位数（毫秒，相对 Unix 纪元）。因 64 位 long 需保留符号位，可正向表示 2^43 毫秒（约 279 年）。</summary>
    public const int TimestampBits = 44;

    /// <summary>时间戳左移位数。</summary>
    public const int TimestampShift = SequenceBits;

    private const long SequenceMask = (1L << SequenceBits) - 1;
    private const long TimestampMax = (1L << TimestampBits) - 1;

    // 时间戳左移 20 位后必须落在 long 正数区间，实际可用上限 = 2^43 - 1（约 279 年，纪元 1970 起算至约 2249 年）。
    private const long TimestampPositiveMax = TimestampMax >> 1;

    private readonly object _lock = new object();
    private readonly long _epochMilliseconds;
    private readonly Func<long> _clockUtcMilliseconds;
    private readonly ClockRollbackStrategy _strategy;
    private readonly int _maxBackwardMilliseconds;

    private long _lastTimestamp = -1L;
    private long _sequence;

    /// <summary>
    /// 构造时间戳 + 计数器生成器。
    /// </summary>
    /// <param name="epochMilliseconds">自定义纪元（UTC 毫秒）；缺省 0 = Unix 纪元，
    /// 此时 <see cref="ExtractTimestamp"/> 还原值即 Unix 毫秒时间戳。必须早于当前时间。</param>
    /// <param name="strategy">时钟回拨处理策略，默认 <see cref="ClockRollbackStrategy.WaitForCatchUp"/>。</param>
    /// <param name="maxBackwardMilliseconds">等待策略下的回拨容忍上限（毫秒），默认 2000。</param>
    /// <param name="utcNowMilliseconds">UTC 毫秒时钟函数（缺省取系统真实时钟）；
    /// 仅建议单元测试注入模拟时钟使用，生产环境保持 null。</param>
    public TimestampCounterIdGenerator(long epochMilliseconds = 0,
        ClockRollbackStrategy strategy = ClockRollbackStrategy.WaitForCatchUp,
        int maxBackwardMilliseconds = 2000,
        Func<long>? utcNowMilliseconds = null)
    {
        if (maxBackwardMilliseconds < 1)
            throw new ArgumentOutOfRangeException(nameof(maxBackwardMilliseconds), maxBackwardMilliseconds, "回拨容忍上限必须大于 0 毫秒。");

        long now = utcNowMilliseconds?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (epochMilliseconds >= now)
            throw new ArgumentOutOfRangeException(nameof(epochMilliseconds), epochMilliseconds, "纪元必须早于当前时间。");

        _epochMilliseconds = epochMilliseconds;
        _strategy = strategy;
        _maxBackwardMilliseconds = maxBackwardMilliseconds;
        _clockUtcMilliseconds = utcNowMilliseconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        EpochMilliseconds = epochMilliseconds;
    }

    /// <summary>发号纪元（UTC 毫秒）。</summary>
    public long EpochMilliseconds { get; }

    /// <summary>时钟回拨处理策略。</summary>
    public ClockRollbackStrategy Strategy => _strategy;

    /// <summary>等待策略下的回拨容忍上限（毫秒）。</summary>
    public int MaxBackwardMilliseconds => _maxBackwardMilliseconds;

    /// <summary>
    /// 生成下一个 ID（线程安全）。时钟大幅回拨且策略为 <see cref="ClockRollbackStrategy.WaitForCatchUp"/> 时抛
    /// <see cref="InvalidOperationException"/>（等待期间时钟冻结的兜底借用除外，见策略注释）；自纪元起超过 44 位
    /// 时间戳可表示范围（数百年后）抛 <see cref="OverflowException"/>。需要非抛语义请用 <see cref="TryNextId(out long)"/>。
    /// </summary>
    public long NextId()
    {
        if (!TryNextCore(out long id, out long backward, out bool timestampOverflow))
        {
            if (timestampOverflow)
                throw new OverflowException(
                    $"时钟早于发号纪元，或自纪元起已超过 {TimestampBits} 位时间戳可表示范围（约 279 年），无法继续发号。请检查系统时钟是否被回拨到纪元之前。");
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

    /// <summary>从 ID 中还原发号时间（UTC 毫秒）。纪元为默认 0 时即 Unix 毫秒时间戳。</summary>
    /// <param name="id">生成器产出的 ID。</param>
    /// <param name="epochMilliseconds">与生成器一致的纪元（缺省 0）。</param>
    public static long ExtractTimestamp(long id, long epochMilliseconds = 0)
        => (id >> TimestampShift) + epochMilliseconds;

    /// <summary>从 ID 中提取毫秒内序列号。</summary>
    public static int ExtractSequence(long id) => (int)(id & SequenceMask);

    private bool TryNextCore(out long id, out long backwardMilliseconds, out bool timestampOverflow)
    {
        id = 0;
        backwardMilliseconds = 0;
        timestampOverflow = false;
        lock (_lock)
        {
            long now = _clockUtcMilliseconds();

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
                    now = _lastTimestamp; // 借用未来时间戳
                }
            }

            if (now == _lastTimestamp)
            {
                _sequence++;
                if (_sequence > SequenceMask)
                {
                    // 序列号发满 1,048,576 个（取值 0~1,048,575）：顺延到下一毫秒（借用策略直接 +1；等待策略等真实时钟前进）。
                    _sequence = 0;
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
            if (elapsed < 0 || elapsed > TimestampPositiveMax)
            {
                // 时钟早于纪元（负 elapsed）或超过 2^43 毫秒正数上限（约 279 年）均拒绝发号，保证 ID 恒为正数
                timestampOverflow = true;
                return false;
            }

            _lastTimestamp = now;
            id = (elapsed << TimestampShift) | _sequence;
            return true;
        }
    }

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
