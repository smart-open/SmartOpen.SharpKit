using System.Runtime.InteropServices;
using System.Text;

namespace SmartOpen.SharpKit.IO;

/// <summary>
/// 基于 Win32 PrivateProfile API 的 INI 读写，仅 Windows 可用。
/// 非 Windows 平台调用时抛出 <see cref="PlatformNotSupportedException"/>。
/// </summary>
public static class IniHelper
{
    private const int MaxValueLength = 32767;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPrivateProfileStringW", SetLastError = true)]
    private static extern uint GetPrivateProfileString(
        string section, string key, string defaultValue, StringBuilder result, uint size, string filePath);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "WritePrivateProfileStringW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrivateProfileString(string section, string? key, string? value, string filePath);

    public static string Read(string filePath, string section, string key, string defaultValue = "")
    {
        EnsureWindows();
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var buffer = new StringBuilder(MaxValueLength);
        _ = GetPrivateProfileString(section, key, defaultValue, buffer, (uint)buffer.Capacity, filePath);
        return buffer.ToString();
    }

    public static int ReadInt(string filePath, string section, string key, int defaultValue = 0)
    {
        var raw = Read(filePath, section, key, defaultValue.ToString());
        return int.TryParse(raw, out var result) ? result : defaultValue;
    }

    public static bool ReadBool(string filePath, string section, string key, bool defaultValue = false)
    {
        var raw = Read(filePath, section, key, defaultValue ? "true" : "false");
        return bool.TryParse(raw, out var result) ? result : defaultValue;
    }

    public static bool Write(string filePath, string section, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return WriteCore(filePath, section, key, value);
    }

    /// <summary>删除指定键；成功返回 true。</summary>
    public static bool DeleteKey(string filePath, string section, string key)
        => WriteCore(filePath, section, key, null);

    /// <summary>删除整个节；成功返回 true。</summary>
    public static bool DeleteSection(string filePath, string section)
        => WriteCore(filePath, section, null, null);

    private static bool WriteCore(string filePath, string section, string? key, string? value)
    {
        EnsureWindows();
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        if (key is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return WritePrivateProfileString(section, key, value, filePath);
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("IniHelper 基于 Win32 API，仅支持 Windows。");
    }
}
