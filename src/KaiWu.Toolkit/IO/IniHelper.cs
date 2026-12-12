using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace KaiWu.Toolkit.IO
{
/// <summary>
/// 基于 Win32 PrivateProfile API 的 INI 读写，仅 Windows 可用。
/// 非 Windows 平台调用时抛出 <see cref="PlatformNotSupportedException"/>。
/// <para>
/// 提供两套 API：
/// 1) 通用版：直接指定节名（<see cref="Read"/>、<see cref="Write"/> 等）；
/// 2) 设备-配方版：以「设备名.配方名」作为节名组织数据（<see cref="WriteValue"/>、<see cref="ReadRecipeConfig"/> 等），
///    适合上位机配方管理场景。注意：设备名中不要包含「.」，否则 <see cref="GetAllDevices"/> 无法正确解析。
/// </para>
/// </summary>
public static class IniHelper
{
    private const int MaxValueLength = 32767;
    private const int InitialBufferBytes = 64 * 1024;
    private const int MaxBufferBytes = 1024 * 1024;

    #region Win32 API 声明
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPrivateProfileStringW", SetLastError = true)]
    private static extern uint GetPrivateProfileString(
        string section, string key, string defaultValue, StringBuilder result, uint size, string filePath);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "WritePrivateProfileStringW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrivateProfileString(string section, string? key, string? value, string filePath);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPrivateProfileSectionNamesW", SetLastError = true)]
    private static extern uint GetPrivateProfileSectionNames(byte[] buffer, uint size, string filePath);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPrivateProfileSectionW", SetLastError = true)]
    private static extern uint GetPrivateProfileSection(string section, byte[] buffer, uint size, string filePath);

    #endregion

    #region 通用读写（直接指定节名）
    public static string Read(string filePath, string section, string key, string defaultValue = "")
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        if (string.IsNullOrWhiteSpace(section)) throw new ArgumentException("参数不能为空或空白。", nameof(section));
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("参数不能为空或空白。", nameof(key));

        filePath = NormalizePath(filePath); // 相对路径下 Win32 会落到 %WINDIR%，必须先绝对化

        // 指数扩容重试：值超过 MaxValueLength 时静默截断（与节读取的扩容策略一致）
        var capacity = 256; // 小缓冲起步：绝大多数 INI 值几十字符，32767 起步每次调用白 alloc 64KB
        while (true)
        {
            var buffer = new StringBuilder(capacity);
            var copied = GetPrivateProfileString(section, key, defaultValue, buffer, (uint)capacity, filePath);
            if (copied < (uint)capacity - 1)
                return buffer.ToString(); // 未截断（含值恰满容量的边界：copied == capacity-2）
            if (capacity >= MaxBufferBytes / 2)
                return buffer.ToString(); // 已达扩容上限：按现有内容返回（与节读取的上限策略一致）
            capacity *= 2;
        }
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
    /// <summary>
    /// 统一绝对化路径：Win32 Get/WritePrivateProfileString 对不含完整路径的文件会在
    /// %WINDIR%（C:\Windows）下读写——相对路径若不先 GetFullPath，目录建在 CWD 而数据却落在 Windows 目录。
    /// </summary>
    private static string NormalizePath(string filePath) => Path.GetFullPath(filePath);

    private static bool WriteCore(string filePath, string section, string? key, string? value)
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        if (string.IsNullOrWhiteSpace(section)) throw new ArgumentException("参数不能为空或空白。", nameof(section));
        if (key != null)
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("参数不能为空或空白。", nameof(key));

        return WritePrivateProfileString(section, key, value, NormalizePath(filePath));
    }
    private static void EnsureWindows()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(
                System.Runtime.InteropServices.OSPlatform.Windows))
            throw new PlatformNotSupportedException("IniHelper 基于 Win32 API，仅支持 Windows。");
    }

    /// <summary>读取全部节名（Unicode 解码；缓冲区不足时按指数扩容重试）。</summary>
    private static string[] ReadSectionNames(string filePath)
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        filePath = NormalizePath(filePath); // 相对路径下 Win32 会落到 %WINDIR%，必须先绝对化
        if (!File.Exists(filePath))
            return Array.Empty<string>();

        var buffer = new byte[InitialBufferBytes];
        uint copied = GetPrivateProfileSectionNames(buffer, (uint)(buffer.Length / 2), filePath);
        while (copied >= (uint)(buffer.Length / 2) - 2 && buffer.Length < MaxBufferBytes)
        {
            buffer = new byte[buffer.Length * 2];
            copied = GetPrivateProfileSectionNames(buffer, (uint)(buffer.Length / 2), filePath);
        }

        return Encoding.Unicode.GetString(buffer, 0, (int)copied * 2)
            .Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>读取指定节的全部「键=值」条目（Unicode 解码；缓冲区不足时按指数扩容重试）。</summary>
    private static string[] ReadSectionEntries(string section, string filePath)
    {
        EnsureWindows();
        if (string.IsNullOrWhiteSpace(section)) throw new ArgumentException("参数不能为空或空白。", nameof(section));
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));
        filePath = NormalizePath(filePath); // 相对路径下 Win32 会落到 %WINDIR%，必须先绝对化
        if (!File.Exists(filePath))
            return Array.Empty<string>();

        var buffer = new byte[InitialBufferBytes];
        uint copied = GetPrivateProfileSection(section, buffer, (uint)(buffer.Length / 2), filePath);
        while (copied >= (uint)(buffer.Length / 2) - 2 && buffer.Length < MaxBufferBytes)
        {
            buffer = new byte[buffer.Length * 2];
            copied = GetPrivateProfileSection(section, buffer, (uint)(buffer.Length / 2), filePath);
        }

        return Encoding.Unicode.GetString(buffer, 0, (int)copied * 2)
            .Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
    }

    #endregion
}
}
