using System;
using System.Linq;
namespace KaiWu.Toolkit.Helpers
{
/// <summary>工控场景常用的数值换算。</summary>
public static class MathHelper
{
    /// <summary>将数值限制在 [min, max] 区间内。</summary>
    public static double Clamp(double value, double min, double max)
    {
        if (min > max)
            throw new ArgumentException("min 不能大于 max。", nameof(min));

        return Math.Min(Math.Max(value, min), max);
    }

    /// <summary>
    /// 判断浮点数在容差内是否等于 0（浮点运算的舍入误差使 == 0 判定不可靠，工控换算/累积误差场景专用）。
    /// <paramref name="value"/> 为 NaN 或 ±∞ 时恒返回 false；±0.0 恒返回 true。
    /// </summary>
    /// <param name="value">待判定的浮点数。</param>
    /// <param name="tolerance">容差（绝对值阈值，默认 1e-9）；必须为非负有限值。</param>
    public static bool IsZero(double value, double tolerance = 1e-9)
    {
        if (double.IsNaN(tolerance) || double.IsInfinity(tolerance) || tolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance), "容差必须为非负有限值。");

        return Math.Abs(value) <= tolerance;
    }

    /// <summary>
    /// 判断单精度浮点数在容差内是否等于 0（<see cref="IsZero(double, double)"/> 的 float 重载）。
    /// float 仅约 7 位有效数字，默认容差放宽为 1e-6（1e-9 已低于 float 可表示精度，恒等于 0 无判定意义）。
    /// <paramref name="value"/> 为 NaN 或 ±∞ 时恒返回 false；±0.0 恒返回 true。
    /// </summary>
    public static bool IsZero(float value, float tolerance = 1e-6f)
    {
        if (float.IsNaN(tolerance) || float.IsInfinity(tolerance) || tolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance), "容差必须为非负有限值。");

        return Math.Abs(value) <= tolerance;
    }

    /// <summary>
    /// 判断 decimal 在容差内是否等于 0（<see cref="IsZero(double, double)"/> 的 decimal 重载）。
    /// decimal 为 28 位有效数字的十进制类型，无 NaN/无穷概念，精确到容差即可。
    /// </summary>
    public static bool IsZero(decimal value, decimal tolerance = 0.000000001m)
    {
        if (tolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance), "容差必须为非负值。");

        return Math.Abs(value) <= tolerance;
    }

    /// <summary>脉冲数换算为毫米。</summary>
    public static double PulsesToMm(long pulses, double mmPerPulse)
    {
        ValidatePulseRatio(mmPerPulse);
        return pulses * mmPerPulse;
    }

    /// <summary>毫米换算为脉冲数，采用四舍五入（远离零）；结果超出 long 范围或非有限值时抛异常（防未检查转换的不可预期结果）。</summary>
    public static long MmToPulses(double mm, double mmPerPulse)
    {
        ValidatePulseRatio(mmPerPulse);
        var quotient = mm / mmPerPulse;
        var rounded = Math.Round(quotient, MidpointRounding.AwayFromZero);
        // 上边界 >=（long.MaxValue 转 double 会舍入到 2^63，恰好拦住所有溢出值）；
        // 下边界严格 <（long.MinValue 可被 double 精确表示且 (long) 转换合法，<= 会误杀恰好等于下界的合法值）
        if (double.IsNaN(rounded) || rounded >= long.MaxValue || rounded < long.MinValue)
            throw new ArgumentOutOfRangeException(nameof(mm), "换算结果超出 long 可表示范围。");
        return (long)rounded;
    }

    /// <summary>线性映射：把 value 从 [fromMin, fromMax] 等比映射到 [toMin, toMax]。零区间、NaN 或无穷区间抛异常；区间外的 value 按数学定义外推。</summary>
    public static double Map(double value, double fromMin, double fromMax, double toMin, double toMax)
    {
        var range = fromMax - fromMin;
        if (double.IsNaN(range) || range == 0 || double.IsInfinity(range))
            throw new ArgumentException("fromMin 与 fromMax 不能相同（或产生 NaN/无穷区间）。", nameof(fromMax));

        return toMin + (value - fromMin) * (toMax - toMin) / range;
    }

    private static void ValidatePulseRatio(double mmPerPulse)
    {
        if (mmPerPulse <= 0 || double.IsNaN(mmPerPulse) || double.IsInfinity(mmPerPulse))
            throw new ArgumentOutOfRangeException(nameof(mmPerPulse), "每脉冲毫米数必须为正有限值。");
    }
}
}
