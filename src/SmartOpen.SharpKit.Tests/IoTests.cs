using SmartOpen.SharpKit.IO;

namespace SharpKit.Tests;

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
        if (!OperatingSystem.IsWindows())
            return;

        var path = Path.Combine(AppContext.BaseDirectory, $"sharpkit-test-{Guid.NewGuid():N}.ini");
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
}
