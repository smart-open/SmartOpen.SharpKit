namespace SmartOpen.SharpKit.Helpers;

/// <summary>时间展示与 Unix 时间戳互转。</summary>
public static class DateTimeHelper
{
    /// <summary>相对时间描述；未来时间统一展示为“刚刚”。</summary>
    public static string ToFriendlyTime(this DateTime value, DateTime? now = null)
    {
        var reference = now ?? DateTime.Now;
        var delta = reference - value;

        if (delta.TotalSeconds < 60)
            return "刚刚";
        if (delta.TotalMinutes < 60)
            return $"{(int)delta.TotalMinutes} 分钟前";
        if (delta.TotalHours < 24)
            return $"{(int)delta.TotalHours} 小时前";
        if (delta.TotalDays < 30)
            return $"{(int)delta.TotalDays} 天前";
        if (delta.TotalDays < 365)
            return $"{(int)(delta.TotalDays / 30)} 个月前";

        return $"{(int)(delta.TotalDays / 365)} 年前";
    }

    /// <summary>转换为 Unix 毫秒时间戳；Unspecified 的 DateTime 按本地时间处理。</summary>
    public static long ToUnixMilliseconds(this DateTime value)
        => new DateTimeOffset(value).ToUnixTimeMilliseconds();

    /// <summary>由 Unix 毫秒时间戳还原为 UTC 时间。</summary>
    public static DateTime FromUnixMilliseconds(long milliseconds)
        => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;

    public static DateTime StartOfDay(this DateTime value) => value.Date;

    public static DateTime EndOfDay(this DateTime value) => value.Date.AddDays(1).AddTicks(-1);
}
