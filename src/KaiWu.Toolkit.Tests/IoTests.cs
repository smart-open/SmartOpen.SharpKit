using System;
using System.IO;
using System.Collections.Generic;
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
}
}
