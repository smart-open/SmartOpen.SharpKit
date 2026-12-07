namespace SmartOpen.SharpKit.Helpers;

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

    /// <summary>脉冲数换算为毫米。</summary>
    public static double PulsesToMm(long pulses, double mmPerPulse)
    {
        ValidatePulseRatio(mmPerPulse);
        return pulses * mmPerPulse;
    }

    /// <summary>毫米换算为脉冲数，采用四舍五入（远离零）。</summary>
    public static long MmToPulses(double mm, double mmPerPulse)
    {
        ValidatePulseRatio(mmPerPulse);
        return (long)Math.Round(mm / mmPerPulse, MidpointRounding.AwayFromZero);
    }

    /// <summary>线性映射：把 value 从 [fromMin, fromMax] 等比映射到 [toMin, toMax]。</summary>
    public static double Map(double value, double fromMin, double fromMax, double toMin, double toMax)
    {
        if (Math.Abs(fromMax - fromMin) < double.Epsilon)
            throw new ArgumentException("fromMin 与 fromMax 不能相同。", nameof(fromMax));

        return toMin + (value - fromMin) * (toMax - toMin) / (fromMax - fromMin);
    }

    private static void ValidatePulseRatio(double mmPerPulse)
    {
        if (mmPerPulse <= 0 || double.IsNaN(mmPerPulse) || double.IsInfinity(mmPerPulse))
            throw new ArgumentOutOfRangeException(nameof(mmPerPulse), "每脉冲毫米数必须为正有限值。");
    }
}
