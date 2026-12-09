using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace KaiWu.Toolkit.Helpers
{
/// <summary>
/// 对象 ↔ Dictionary&lt;string, string&gt; 通用转换帮助类（配方持久化、PLC 数据导出等场景）。
/// </summary>
public static class ObjectConverterHelper
{
    // 反射缓存（net48 GetProperties 每次调用 5~30µs + 数组分配；批量转换场景缓存后吞吐提升 10~50 倍）
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, PropertyInfo[]> ReadableProps =
        new System.Collections.Concurrent.ConcurrentDictionary<Type, PropertyInfo[]>();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, PropertyInfo[]> WritableProps =
        new System.Collections.Concurrent.ConcurrentDictionary<Type, PropertyInfo[]>();

    private static PropertyInfo[] GetReadableProperties(Type type)
        => ReadableProps.GetOrAdd(type, t =>
            t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
             .Where(p => p.CanRead && p.GetIndexParameters().Length == 0) // 只取可读的非索引器属性
             .ToArray());

    private static PropertyInfo[] GetWritableProperties(Type type)
        => WritableProps.GetOrAdd(type, t =>
            t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
             .Where(p => p.CanWrite && p.GetIndexParameters().Length == 0) // 只取可写的非索引器属性
             .ToArray());

    /// <summary>将对象转换为 Dictionary&lt;string, string&gt;（obj 为 null 时返回空字典）。</summary>
    public static Dictionary<string, string> ToDictionary<T>(T? obj) where T : class
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (obj is null)
            return dict;

        foreach (var prop in GetReadableProperties(typeof(T)))
        {
            object? value = prop.GetValue(obj);
            dict[prop.Name] = value switch
            {
                null => string.Empty,
                DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            };
        }
        return dict;
    }

    /// <summary>将 List&lt;T&gt; 转换为 List&lt;Dictionary&lt;string, string&gt;&gt;（list 为 null 时返回空列表）。</summary>
    public static List<Dictionary<string, string>> ToDictionaryList<T>(List<T>? list) where T : class
    {
        var dictList = new List<Dictionary<string, string>>();
        if (list is null)
            return dictList;

        foreach (var item in list)
            dictList.Add(ToDictionary(item));
        return dictList;
    }

    /// <summary>将 List&lt;Dictionary&lt;string, string&gt;&gt; 转换为 List&lt;T&gt;（list 为 null 时返回空列表）。</summary>
    public static List<T> ToObjectList<T>(List<Dictionary<string, string>>? list) where T : class, new()
    {
        var objList = new List<T>();
        if (list is null)
            return objList;

        foreach (var item in list)
            objList.Add(ToObject<T>(item));
        return objList;
    }

    /// <summary>
    /// 将 Dictionary&lt;string, string&gt; 转换为对象：自动处理 int/double/bool/DateTime/枚举/可空类型；
    /// 单个字段转换失败只静默跳过该字段（不写控制台），不影响其余字段。
    /// </summary>
    public static T ToObject<T>(Dictionary<string, string>? dict) where T : class, new()
    {
        var obj = new T();
        if (dict is null || dict.Count == 0)
            return obj;

        foreach (var prop in GetWritableProperties(typeof(T)))
        {
            if (!dict.TryGetValue(prop.Name, out string? strValue) || string.IsNullOrWhiteSpace(strValue))
                continue;

            try
            {
                var targetType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                object? converted = ConvertFromString(strValue, targetType);
                if (converted != null)
                    prop.SetValue(obj, converted);
            }
            catch
            {
                // 某个字段转换失败（比如 PLC 数据是 "Error" 但属性是 float）→ 只跳过该字段，
                // 不影响其余字段。类库不写控制台，需要诊断时在调用方包 try/catch 或记录日志。
            }
        }
        return obj;
    }

    /// <summary>
    /// 字符串 → 任意基础类型转换（全库唯一实现，Excel 导入等场景复用）。
    /// 支持 string/bool（true/false/1/0/是/否）/枚举/DateTime/Guid/TimeSpan 及数值类型；
    /// 固定 InvariantCulture；无法转换时返回 null。
    /// </summary>
    public static object? ConvertFromString(string value, Type targetType)
    {
        if (targetType == typeof(string))
            return value;

        if (targetType == typeof(bool))
        {
            if (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1" || value == "是")
                return true;
            if (value.Equals("false", StringComparison.OrdinalIgnoreCase) || value == "0" || value == "否")
                return false;
            return null;
        }

        if (targetType.IsEnum)
        {
            // net48 无 Enum.TryParse(Type, ...) 重载；Enum.Parse + IsDefined 双重校验
            // （Parse 对未定义数字也返回成功，IsDefined 拒绝 "999" 这类输入）
            try
            {
                var parsed = Enum.Parse(targetType, value, ignoreCase: true);
                return Enum.IsDefined(targetType, parsed) ? parsed : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        if (targetType == typeof(DateTime))
            return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt)
                ? (object?)dt
                : null;

        if (targetType == typeof(Guid))
            return Guid.TryParse(value, out var guid) ? (object?)guid : null;

        if (targetType == typeof(TimeSpan))
            return TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var ts) ? (object?)ts : null;

        try
        {
            return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }
}
}
