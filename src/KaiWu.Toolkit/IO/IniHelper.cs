using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace KaiWu.Toolkit.IO
{
/// <summary>
/// INI 文件读写（托管解析实现，不调用 Win32 API；仅 Windows 可用，非 Windows 平台调用时抛出 <see cref="PlatformNotSupportedException"/>）。
/// <para>
/// 编码行为：
/// 1) 写出：一律 UTF-8 带 BOM——任意系统 ANSI 代码页（如 en-US 的 Windows-1252）下写入中文均不丢失，
///    且记事本等旧读取器可正确识别；
/// 2) 读取：带 BOM 按 BOM 解码（UTF-8/UTF-16 LE）；无 BOM 先按 UTF-8 严格模式解码，字节序列非法时
///    回退系统 ANSI 代码页（<see cref="Encoding.Default"/>）——旧版本经 Win32 API 以 ANSI 写出的存量 INI 文件仍可读。
/// </para>
/// <para>
/// 提供两套 API：
/// 1) 通用版：直接指定节名（<see cref="Read"/>、<see cref="Write"/> 等）；
/// 2) 设备-配方版：以「设备名.配方名」作为节名组织数据（<see cref="WriteValue"/>、<see cref="ReadRecipeConfig"/> 等），
///    适合上位机配方管理场景。注意：设备名中不要包含「.」，否则 <see cref="GetAllDevices"/> 无法正确解析。
/// </para>
/// <para>
/// 解析口径与 Win32 PrivateProfile 系 API 对齐（均在 Windows 实机以 GetPrivateProfileStringW/
/// GetPrivateProfileSectionW/GetPrivateProfileSectionNamesW 实测核对）：节名/键名匹配忽略大小写；
/// 读取时去除值的首尾空白与两侧成对的单/双引号；值中的「;」按普通字符保留（Win32 实测不剥离行内注释，
/// 仅忽略以「;」开头的整行注释）；未闭合的「[节名」行同样按节处理；节内注释与空行在重写文件时原样保留。
/// </para>
/// </summary>
public static class IniHelper
{
    /// <summary>写出编码：UTF-8 带 BOM（任意系统 ANSI 代码页下中文不丢失，记事本等旧读取器可识别）。</summary>
    private static readonly Encoding WriteEncoding = new UTF8Encoding(true);

    /// <summary>
    /// 无 BOM 时的 UTF-8 严格解码器：字节序列非法时抛出 <see cref="DecoderFallbackException"/>
    /// 而不是静默替换为 U+FFFD，用于触发向 ANSI 代码页的回退判定。
    /// </summary>
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    #region 通用读写（直接指定节名）
    public static string Read(string filePath, string section, string key, string defaultValue = "")
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        if (string.IsNullOrWhiteSpace(section)) throw new ArgumentException("参数不能为空或空白。", nameof(section));
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("参数不能为空或空白。", nameof(key));

        // 文件不存在时返回默认值（与原 Win32 GetPrivateProfileString 行为一致）
        return FindValue(NormalizePath(filePath), section, key) ?? defaultValue;
    }
    public static int ReadInt(string filePath, string section, string key, int defaultValue = 0)
    {
        var raw = Read(filePath, section, key, defaultValue.ToString(CultureInfo.InvariantCulture));
        return int.TryParse(raw, out var result) ? result : defaultValue;
    }
    public static double ReadDouble(string filePath, string section, string key, double defaultValue = 0)
    {
        var raw = Read(filePath, section, key,
            defaultValue.ToString(CultureInfo.InvariantCulture));
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result
            : defaultValue;
    }
    public static bool ReadBool(string filePath, string section, string key, bool defaultValue = false)
    {
        var raw = Read(filePath, section, key, defaultValue ? "true" : "false");
        return ParseBool(raw, defaultValue);
    }
    public static bool Write(string filePath, string section, string key, string value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        return WriteCore(filePath, section, key, value);
    }

    /// <summary>删除指定键；成功返回 true。</summary>
    public static bool DeleteKey(string filePath, string section, string key)
        => WriteCore(filePath, section, key, null);

    /// <summary>删除整个节；成功返回 true。</summary>
    public static bool DeleteSection(string filePath, string section)
        => WriteCore(filePath, section, null, null);

    /// <summary>获取 INI 文件中全部节名；文件不存在时返回空数组。</summary>
    public static string[] GetSectionNames(string filePath)
        => ReadSectionNames(filePath);

    #endregion

    #region 设备-配方读写（节名 = 设备名.配方名）

    /// <summary>写入配方中单个属性；目录不存在时自动创建。成功返回 true。</summary>
    public static bool WriteValue(string device, string recipe, string key, string value, string filePath)
    {
        EnsureFileAndDirExist(filePath);
        return Write(filePath, GetRecipeSection(device, recipe), key, value);
    }

    /// <summary>读取配方中单个属性值。</summary>
    public static string ReadValue(string device, string recipe, string key, string defaultValue, string filePath)
        => Read(filePath, GetRecipeSection(device, recipe), key, defaultValue);

    /// <summary>读取配方中的整型属性；解析失败返回默认值。</summary>
    public static int ReadIntValue(string device, string recipe, string key, int defaultValue, string filePath)
        => int.TryParse(ReadValue(device, recipe, key, defaultValue.ToString(CultureInfo.InvariantCulture), filePath),
            out var result) ? result : defaultValue;

    /// <summary>读取配方中的浮点属性（固定 InvariantCulture，不受系统区域设置影响）。</summary>
    public static double ReadDoubleValue(string device, string recipe, string key, double defaultValue, string filePath)
        => double.TryParse(ReadValue(device, recipe, key, defaultValue.ToString(CultureInfo.InvariantCulture), filePath),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : defaultValue;

    /// <summary>读取配方中的布尔属性（兼容 1/0/yes/no/on/off 写法，忽略大小写）；解析失败返回默认值。</summary>
    public static bool ReadBoolValue(string device, string recipe, string key, bool defaultValue, string filePath)
        => ParseBool(ReadValue(device, recipe, key, defaultValue ? "true" : "false", filePath), defaultValue);

    /// <summary>
    /// 一次性写入整个配方的所有属性（先清空该节再写入，防止旧键残留）；目录不存在时自动创建。
    /// 键为空白的条目会被跳过。全部写入成功返回 true。
    /// </summary>
    public static bool WriteRecipeConfig(string device, string recipe,
        IEnumerable<KeyValuePair<string, string>> config, string filePath)
    {
        if (config is null) throw new ArgumentNullException(nameof(config));
        EnsureFileAndDirExist(filePath);
        var section = GetRecipeSection(device, recipe);

        // 先清除原有数据，防止旧键残留
        if (!WriteCore(filePath, section, null, null))
            return false;

        foreach (var kvp in config)
        {
            if (string.IsNullOrWhiteSpace(kvp.Key))
                continue;
            if (!WriteCore(filePath, section, kvp.Key, kvp.Value ?? string.Empty))
                return false;
        }
        return true;
    }

    /// <summary>一次性读取整个配方的所有属性；节或文件不存在时返回空字典。</summary>
    public static Dictionary<string, string> ReadRecipeConfig(string device, string recipe, string filePath)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ReadSectionEntries(GetRecipeSection(device, recipe), filePath))
        {
            int index = entry.IndexOf('=');
            if (index <= 0)
                continue;
            result[entry.Substring(0, index).Trim()] = entry.Substring(index + 1).Trim();
        }
        return result;
    }

    /// <summary>删除整个配方（节）；成功返回 true。</summary>
    public static bool DeleteRecipe(string device, string recipe, string filePath)
        => DeleteSection(filePath, GetRecipeSection(device, recipe));

    /// <summary>判断指定配方是否存在。</summary>
    public static bool RecipeExists(string device, string recipe, string filePath)
        => Array.Exists(ReadSectionNames(filePath),
            s => string.Equals(s, GetRecipeSection(device, recipe), StringComparison.OrdinalIgnoreCase));

    /// <summary>获取指定设备下的所有配方名（节名去掉「设备名.」前缀），忽略大小写。</summary>
    public static List<string> GetAllRecipes(string device, string filePath)
    {
        var recipes = new List<string>();
        if (string.IsNullOrWhiteSpace(device))
            return recipes;

        var prefix = $"{device.Trim()}.";
        foreach (var section in ReadSectionNames(filePath))
        {
            if (section.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && section.Length > prefix.Length)
                recipes.Add(section.Substring(prefix.Length));
        }
        return recipes;
    }

    /// <summary>获取 INI 文件中所有设备名（节名中第一个「.」之前的部分），返回按名称排序的去重列表。</summary>
    public static List<string> GetAllDevices(string filePath)
    {
        var devices = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in ReadSectionNames(filePath))
        {
            int dot = section.IndexOf('.');
            if (dot > 0)
                devices.Add(section.Substring(0, dot));
        }
        return new List<string>(devices);
    }

    #endregion

    #region 内部实现

    /// <summary>宽容布尔解析：兼容 INI 生态常见的 1/0 写法（GetPrivateProfileInt 风格，忽略大小写）。</summary>
    private static bool ParseBool(string raw, bool defaultValue)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "true":
            case "1":
            case "yes":
            case "on":
                return true;
            case "false":
            case "0":
            case "no":
            case "off":
                return false;
            default:
                return defaultValue;
        }
    }

    /// <summary>拼接配方节名；设备/配方为空白时使用默认值。</summary>
    private static string GetRecipeSection(string device, string recipe)
    {
        device = string.IsNullOrWhiteSpace(device) ? "DefaultDevice" : device.Trim();
        recipe = string.IsNullOrWhiteSpace(recipe) ? "DefaultRecipe" : recipe.Trim();
        return $"{device}.{recipe}";
    }

    /// <summary>确保 INI 文件所在目录存在。</summary>
    private static void EnsureFileAndDirExist(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
    }
    /// <summary>统一绝对化路径：避免相对路径在不同工作目录下语义漂移，调用方拿到的一律是完整路径。</summary>
    private static string NormalizePath(string filePath) => Path.GetFullPath(filePath);

    private static bool WriteCore(string filePath, string section, string? key, string? value)
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        if (string.IsNullOrWhiteSpace(section)) throw new ArgumentException("参数不能为空或空白。", nameof(section));
        if (key != null)
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("参数不能为空或空白。", nameof(key));

        var path = NormalizePath(filePath);
        try
        {
            var lines = File.Exists(path) ? ParseIniText(ReadIniText(path)) : new List<IniLine>();

            if (key is null)
            {
                // key 与 value 均为 null：删除整个节（节头连同节内全部条目）
                RemoveSection(lines, section);
            }
            else if (value is null)
            {
                // value 为 null：删除单个键
                RemoveKey(lines, section, key);
            }
            else
            {
                UpsertKey(lines, section, key, value);
            }

            // 一律 UTF-8 带 BOM 整体重写：任意系统 ANSI 代码页下中文均不丢失
            WriteIniText(path, SerializeIniText(lines));
            return true;
        }
        catch (IOException)
        {
            return false; // 文件被占用/磁盘故障等：与原 Win32 失败语义一致，返回 false 不抛异常
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
    private static void EnsureWindows()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(
                System.Runtime.InteropServices.OSPlatform.Windows))
            throw new PlatformNotSupportedException("IniHelper 仅支持 Windows。");
    }

    /// <summary>读取全部节名（按文件中出现顺序；文件不存在时返回空数组）。</summary>
    private static string[] ReadSectionNames(string filePath)
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        filePath = NormalizePath(filePath);
        if (!File.Exists(filePath))
            return Array.Empty<string>();

        var names = new List<string>();
        foreach (var line in ParseIniText(ReadIniText(filePath)))
            if (line.Kind == IniLine.KindSection)
                names.Add(line.Key);
        return names.ToArray();
    }

    /// <summary>读取指定节的全部「键=值」条目（节名忽略大小写；节或文件不存在时返回空数组）。</summary>
    private static string[] ReadSectionEntries(string section, string filePath)
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(section)) throw new ArgumentException("参数不能为空或空白。", nameof(section));
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        filePath = NormalizePath(filePath);
        if (!File.Exists(filePath))
            return Array.Empty<string>();

        var entries = new List<string>();
        bool inSection = false;
        foreach (var line in ParseIniText(ReadIniText(filePath)))
        {
            if (line.Kind == IniLine.KindSection)
            {
                if (inSection)
                    break; // 目标节已扫描完毕，遇到下一个节头即结束
                inSection = string.Equals(line.Key, section, StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection || line.Kind == IniLine.KindCommentOrBlank)
                continue;
            if (line.Kind == IniLine.KindKeyValue)
            {
                // Win32 实测（GetPrivateProfileSectionW）：键值行返回「键=去首尾空白的原文」，
                // 引号与「;」均保留（引号剥离仅发生在 GetPrivateProfileString 逐键读取时）
                entries.Add(line.Key + "=" + line.Text);
            }
            else
                entries.Add(line.Text); // 节内无法解析的行按原文返回（与 Win32 GetPrivateProfileSection 行为一致）
        }
        return entries.ToArray();
    }

    /// <summary>
    /// 读取 INI 全文并按编码回退链解码：有 UTF-8/UTF-16 LE BOM 时按 BOM 解码；无 BOM 先按 UTF-8
    /// 严格模式解码，字节序列非法（典型为旧版本经 Win32 API 以系统 ANSI 代码页写出的存量文件）时
    /// 回退 <see cref="Encoding.Default"/>。
    /// </summary>
    private static string ReadIniText(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Default.GetString(bytes);
        }
    }

    /// <summary>以 UTF-8 带 BOM 写出 INI 全文。</summary>
    private static void WriteIniText(string filePath, string content)
        => File.WriteAllText(filePath, content, WriteEncoding);

    /// <summary>查找指定文件中「节内键」的值（节名/键名均忽略大小写）；文件、节或键不存在时返回 null。</summary>
    private static string? FindValue(string filePath, string section, string key)
    {
        if (!File.Exists(filePath))
            return null;
        var lines = ParseIniText(ReadIniText(filePath));
        int sectionIndex = IndexOfSection(lines, section);
        if (sectionIndex < 0)
            return null;
        int keyIndex = IndexOfKey(lines, sectionIndex, key);
        return keyIndex < 0 ? null : lines[keyIndex].Value;
    }

    /// <summary>把 INI 文本解析为行序列（节名/键名保留原大小写，匹配时忽略大小写；注释与空行原文保留）。</summary>
    private static List<IniLine> ParseIniText(string content)
    {
        var lines = new List<IniLine>();
        foreach (var raw in content.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith(";", StringComparison.Ordinal))
            {
                lines.Add(new IniLine(IniLine.KindCommentOrBlank, string.Empty, string.Empty, line));
                continue;
            }
            if (trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                // Win32 实测：未闭合的「[节名」同样按节处理（GetPrivateProfileSectionNames 返回该节名）
                var name = trimmed.EndsWith("]", StringComparison.Ordinal)
                    ? trimmed.Substring(1, trimmed.Length - 2)
                    : trimmed.Substring(1);
                lines.Add(new IniLine(IniLine.KindSection, name.Trim(), string.Empty, string.Empty));
                continue;
            }
            int equal = trimmed.IndexOf('=');
            if (equal > 0)
            {
                var key = trimmed.Substring(0, equal).Trim();
                // Win32 实测：值中的「;」按普通字符保留（GetPrivateProfileString 不剥离行内注释）
                var rawValue = trimmed.Substring(equal + 1).Trim();
                lines.Add(new IniLine(IniLine.KindKeyValue, key, Unquote(rawValue), rawValue));
                continue;
            }
            lines.Add(new IniLine(IniLine.KindOther, string.Empty, string.Empty, line));
        }
        return lines;
    }

    /// <summary>把行序列还原为 INI 文本（行间 CRLF，注释与空行原样回写）。</summary>
    private static string SerializeIniText(List<IniLine> lines)
    {
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case IniLine.KindSection:
                    sb.Append('[').Append(line.Key).Append(']').Append("\r\n");
                    break;
                case IniLine.KindKeyValue:
                    sb.Append(line.Key).Append('=').Append(line.Value).Append("\r\n");
                    break;
                default:
                    sb.Append(line.Text).Append("\r\n");
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>去除值两侧成对的单/双引号（与 Win32 GetPrivateProfileString 行为一致；仅逐键读取时剥离，节读取保留原文）。</summary>
    private static string Unquote(string value)
    {
        if (value.Length >= 2)
        {
            var first = value[0];
            var last = value[value.Length - 1];
            if ((first == '"' && last == '"') || (first == '\'' && last == '\''))
                return value.Substring(1, value.Length - 2);
        }
        return value;
    }

    /// <summary>查找节在行序列中的索引（忽略大小写）；未找到返回 -1。</summary>
    private static int IndexOfSection(List<IniLine> lines, string section)
    {
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Kind == IniLine.KindSection
                && string.Equals(lines[i].Key, section, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>在指定节内查找键值行的索引（忽略大小写，节边界止于下一个节头）；未找到返回 -1。</summary>
    private static int IndexOfKey(List<IniLine> lines, int sectionIndex, string key)
    {
        for (int i = sectionIndex + 1; i < lines.Count; i++)
        {
            if (lines[i].Kind == IniLine.KindSection)
                return -1; // 已进入下一个节
            if (lines[i].Kind == IniLine.KindKeyValue
                && string.Equals(lines[i].Key, key, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    /// <summary>删除整个节（节头连同节内全部条目，止于下一个节头）；节不存在时为无操作。</summary>
    private static void RemoveSection(List<IniLine> lines, string section)
    {
        int si = IndexOfSection(lines, section);
        if (si < 0)
            return;
        int end = si + 1;
        while (end < lines.Count && lines[end].Kind != IniLine.KindSection)
            end++;
        lines.RemoveRange(si, end - si);
    }

    /// <summary>删除节内单个键；节或键不存在时为无操作。</summary>
    private static void RemoveKey(List<IniLine> lines, string section, string key)
    {
        int si = IndexOfSection(lines, section);
        if (si < 0)
            return;
        int ki = IndexOfKey(lines, si, key);
        if (ki >= 0)
            lines.RemoveAt(ki);
    }

    /// <summary>
    /// 在节内写入键（已存在则替换值，不存在则插入节内最后一个键值行之后）；
    /// 节不存在时在文件末尾追加新节（与既有内容之间保留一个空行，便于人工编辑）。
    /// </summary>
    private static void UpsertKey(List<IniLine> lines, string section, string key, string value)
    {
        int si = IndexOfSection(lines, section);
        if (si < 0)
        {
            if (lines.Count > 0)
                lines.Add(new IniLine(IniLine.KindCommentOrBlank, string.Empty, string.Empty, string.Empty));
            lines.Add(new IniLine(IniLine.KindSection, section, string.Empty, string.Empty));
            lines.Add(new IniLine(IniLine.KindKeyValue, key, value, string.Empty));
            return;
        }

        int ki = IndexOfKey(lines, si, key);
        if (ki >= 0)
        {
            lines[ki] = new IniLine(IniLine.KindKeyValue, key, value, string.Empty);
            return;
        }

        int insert = si + 1;
        for (int i = si + 1; i < lines.Count && lines[i].Kind != IniLine.KindSection; i++)
            if (lines[i].Kind == IniLine.KindKeyValue)
                insert = i + 1;
        lines.Insert(insert, new IniLine(IniLine.KindKeyValue, key, value, string.Empty));
    }

    /// <summary>
    /// INI 行模型：节头（<see cref="KindSection"/>）/键值（<see cref="KindKeyValue"/>）/
    /// 注释与空行（<see cref="KindCommentOrBlank"/>）/其余无法解析的行（<see cref="KindOther"/>）。
    /// </summary>
    private sealed class IniLine
    {
        public const int KindSection = 0;
        public const int KindKeyValue = 1;
        public const int KindCommentOrBlank = 2;
        public const int KindOther = 3;

        public IniLine(int kind, string key, string value, string text)
        {
            Kind = kind;
            Key = key;
            Value = value;
            Text = text;
        }

        /// <summary>行类型。</summary>
        public int Kind { get; }
        /// <summary>节头：节名；键值：键名（已去除首尾空白）。</summary>
        public string Key { get; }
        /// <summary>键值：值（已去两侧成对引号、去首尾空白；「;」按普通字符保留）。</summary>
        public string Value { get; }
        /// <summary>
        /// 注释/空行/其他行的原文；键值行为「键=」右侧去首尾空白的原始值文本（未去引号），
        /// 供按 Win32 GetPrivateProfileSection 口径的节读取原样返回。
        /// </summary>
        public string Text { get; }
    }

    #endregion
}
}
