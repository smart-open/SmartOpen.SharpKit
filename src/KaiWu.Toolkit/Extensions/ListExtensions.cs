using System;
using System.Collections.Generic;
using System.Linq;
namespace KaiWu.Toolkit.Extensions
{
/// <summary>集合常用扩展。</summary>
public static class ListExtensions
{
    public static bool IsNullOrEmpty<T>(this IReadOnlyCollection<T>? source)
        => source is null || source.Count == 0;

    /// <summary>
    /// 逐项执行处理器；单个元素失败不会中断遍历，异常经 <paramref name="onError"/> 上报。
    /// </summary>
    public static void ForEachSafe<T>(this IEnumerable<T>? source, Action<T> action, Action<T, Exception>? onError = null)
    {
        if (action is null) throw new ArgumentNullException(nameof(action));
        if (source is null)
            return;

        foreach (var item in source)
        {
            try
            {
                action(item);
            }
            catch (Exception ex)
            {
                // onError 回调自身异常不得中断"单元素失败不中断遍历"契约
                try { onError?.Invoke(item, ex); }
                catch (Exception cbEx) { System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit ForEachSafe onError 回调异常: {cbEx}"); }
            }
        }
    }

    /// <summary>返回与源集合解耦的只读快照；源为 null 时返回空数组。</summary>
    public static IReadOnlyList<T> AsReadOnlyCopy<T>(this IEnumerable<T>? source)
        => source is null ? Array.Empty<T>() : source.ToArray();
}
}
