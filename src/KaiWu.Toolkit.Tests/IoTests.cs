using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using Xunit;
using KaiWu.Toolkit.IO;

namespace KaiWu.Toolkit.Tests
{
public class IoTests
{
    [Fact]
    public void CsvHelper_ParsesQuotedFieldsAndNewlines()
    {
        var rows = CsvHelper.Parse("name,note\r\n\"a,b\",\"line1\nline2\"\r\n\"say \"\"hi\"\"\",1\n");

        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { "name", "note" }, rows[0]);
        Assert.Equal(new[] { "a,b", "line1\nline2" }, rows[1]);
        Assert.Equal(new[] { "say \"hi\"", "1" }, rows[2]);
    }

    [Fact]
    public void CsvHelper_StripsUtf8Bom()
    {
        // Excel/记事本导出的 CSV 极常见带 BOM：不剥离会导致首个表头带 BOM 映射失败
        var rows = CsvHelper.Parse("\uFEFFname,note\r\nv1,v2");
        Assert.Equal(new[] { "name", "note" }, rows[0]); // 表头不含 BOM
        Assert.Equal(new[] { "v1", "v2" }, rows[1]);
    }


    [Fact]
    public void CsvHelper_SerializeRoundTrip()
    {
        var source = new[]
        {
            new[] { "a,b", "plain" },
            new[] { "say \"hi\"", "line\nbreak" }
        };

        Assert.Equal(source, CsvHelper.Parse(CsvHelper.Serialize(source)));
    }

    [Fact]
    public void CsvHelper_EscapeHandlesNullAndSpecialChars()
    {
        Assert.Equal("", CsvHelper.Escape(null));
        Assert.Equal("plain", CsvHelper.Escape("plain"));
        Assert.Equal("\"a,b\"", CsvHelper.Escape("a,b"));
        Assert.Equal("\"a\"\"b\"", CsvHelper.Escape("a\"b"));
    }

    [Fact]
    public void CsvHelper_NullInputThrows()
    {
        Assert.Throws<ArgumentNullException>(() => CsvHelper.Parse(null!));
        Assert.Throws<ArgumentNullException>(() => CsvHelper.Serialize(null!));
    }

    [Fact]
    public void IniHelper_ReadWriteOnWindows()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return;

        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-toolkit-test-{Guid.NewGuid():N}.ini");
        try
        {
            Assert.True(IniHelper.Write(path, "PLC", "Ip", "192.168.0.1"));
            Assert.True(IniHelper.Write(path, "PLC", "Port", "102"));

            Assert.Equal("192.168.0.1", IniHelper.Read(path, "PLC", "Ip"));
            Assert.Equal(102, IniHelper.ReadInt(path, "PLC", "Port", 0));
            Assert.Equal("default", IniHelper.Read(path, "PLC", "Missing", "default"));

            Assert.True(IniHelper.DeleteKey(path, "PLC", "Ip"));
            Assert.Equal("default", IniHelper.Read(path, "PLC", "Ip", "default"));
            Assert.True(IniHelper.DeleteSection(path, "PLC"));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void IniHelper_DeviceRecipeRoundTrip()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return;

        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-toolkit-recipe-{Guid.NewGuid():N}.ini");
        try
        {
            var config = new Dictionary<string, string>
            {
                ["Ip"] = "192.168.0.10",
                ["Port"] = "102",
                ["Ratio"] = "1.5",
                ["名称"] = "上位机配方"
            };

            Assert.True(IniHelper.WriteRecipeConfig("PLC1", "配方A", config, path));

            Assert.Equal("192.168.0.10", IniHelper.ReadValue("PLC1", "配方A", "Ip", "", path));
            Assert.Equal(102, IniHelper.ReadIntValue("PLC1", "配方A", "Port", 0, path));
            Assert.Equal(1.5, IniHelper.ReadDoubleValue("PLC1", "配方A", "Ratio", 0, path));
            Assert.Equal("上位机配方", IniHelper.ReadValue("PLC1", "配方A", "名称", "", path));
            Assert.True(IniHelper.RecipeExists("PLC1", "配方A", path));

            var readBack = IniHelper.ReadRecipeConfig("PLC1", "配方A", path);
            Assert.Equal(config.Count, readBack.Count);
            foreach (var kvp in config)
                Assert.Equal(kvp.Value, readBack[kvp.Key]);

            Assert.Equal(new[] { "配方A" }, IniHelper.GetAllRecipes("PLC1", path));
            Assert.Equal(new[] { "PLC1" }, IniHelper.GetAllDevices(path));

            // 整体重写应清除旧键，防止残留
            Assert.True(IniHelper.WriteRecipeConfig("PLC1", "配方A",
                new Dictionary<string, string> { ["New"] = "1" }, path));
            Assert.Equal("", IniHelper.ReadValue("PLC1", "配方A", "Ip", "", path));
            Assert.Equal("1", IniHelper.ReadValue("PLC1", "配方A", "New", "", path));

            Assert.True(IniHelper.DeleteRecipe("PLC1", "配方A", path));
            Assert.Empty(IniHelper.ReadRecipeConfig("PLC1", "配方A", path));
            Assert.Empty(IniHelper.GetAllRecipes("PLC1", path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void IniHelper_BlankDeviceFallsBackToDefaultSection()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return;

        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-toolkit-default-{Guid.NewGuid():N}.ini");
        try
        {
            Assert.True(IniHelper.WriteValue("", "默认配方", "K", "V", path));
            Assert.Equal("V", IniHelper.ReadValue("DefaultDevice", "默认配方", "K", "", path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void IniHelper_WriteCreatesUtf8WithBom()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return;

        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-toolkit-bom-{Guid.NewGuid():N}.ini");
        try
        {
            Assert.True(IniHelper.Write(path, "PLC", "名称", "上位机配方"));

            // 写出必须带 UTF-8 BOM：任意系统 ANSI 代码页（CI en-US = Windows-1252）下中文都不丢失
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            Assert.Equal("上位机配方", IniHelper.Read(path, "PLC", "名称"));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void IniHelper_ReadWithoutBom_FallsBackToAnsiCodepage()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return;

        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-toolkit-ansi-{Guid.NewGuid():N}.ini");
        try
        {
            // 代码页无关构造：字节流不含 BOM，且含单个 0xE9 字节（后跟 CR，任何代码页下都不是合法 UTF-8 序列），
            // 用于验证「无 BOM → UTF-8 严格模式失败 → 回退 Encoding.Default」的读取链路。
            // 期望值同样用 Encoding.Default 计算得出，与具体系统代码页无关；
            // 若实现退化为替换回退的宽松 UTF-8 解码，en-US（1252）下将得到 U+FFFD 而断言失败。
            var bytes = new byte[]
            {
                (byte)'[', (byte)'D', (byte)'e', (byte)'v', (byte)']', (byte)'\r', (byte)'\n',
                (byte)'K', (byte)'e', (byte)'y', (byte)'=', 0xE9, (byte)'\r', (byte)'\n'
            };
            File.WriteAllBytes(path, bytes);

            Assert.Equal(Encoding.Default.GetString(new byte[] { 0xE9 }),
                IniHelper.Read(path, "Dev", "Key", "MISSING"));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void IniHelper_ParseMatchesWin32Semantics()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return;

        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-toolkit-win32-sem-{Guid.NewGuid():N}.ini");
        try
        {
            // Win32 实测口径锁定（GetPrivateProfileStringW/GetPrivateProfileSectionW 于 Windows 实机核对）：
            // 1) 值中的「;」按普通字符保留——Win32 不剥离行内注释，仅忽略以「;」开头的整行注释
            Assert.True(IniHelper.Write(path, "W", "Semi", "a;b"));
            Assert.Equal("a;b", IniHelper.Read(path, "W", "Semi", "MISSING"));

            // 2) 成对引号仅在逐键读取时剥离（GetPrivateProfileString 口径）
            Assert.True(IniHelper.Write(path, "W", "Quoted", "\"abc\""));
            Assert.Equal("abc", IniHelper.Read(path, "W", "Quoted", "MISSING"));

            // 3) 节读取（GetPrivateProfileSection 口径）返回去首尾空白的原文：引号与「;」均保留
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes(
                "[D.R]\r\nK=\"abc\"\r\nS=a;b\r\n  Spaced  =  v  \r\n"));
            var cfg = IniHelper.ReadRecipeConfig("D", "R", path);
            Assert.Equal(3, cfg.Count);
            Assert.Equal("\"abc\"", cfg["K"]);
            Assert.Equal("a;b", cfg["S"]);
            Assert.Equal("v", cfg["Spaced"]);

            // 4) 同节重名键取首个（Win32 实测）；节内注释与空行不进入节读取结果
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes(
                "[D2.A]\r\nA=FIRST\r\nA=SECOND\r\n; comment\r\n\r\n[Next]\r\nB=1\r\n"));
            Assert.Equal("FIRST", IniHelper.Read(path, "D2.A", "A", "MISSING"));
            var dup = IniHelper.ReadRecipeConfig("D2", "A", path);
            Assert.Equal("SECOND", dup["A"]); // 字典键冲突后者覆盖（与旧 Win32 实现行为一致）；逐键读取仍取首个
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
}
