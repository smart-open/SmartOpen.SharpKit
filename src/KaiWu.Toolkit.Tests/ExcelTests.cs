using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using KaiWu.Toolkit.Excel;

namespace KaiWu.Toolkit.Tests
{
public class ExcelTests
{
    private class BoolCnConverter : IExcelValueConverter
    {
        public object? ConvertToExcel(object? value) => value is true ? "是" : "否";

        public object? ConvertToModel(string cellValue)
            => cellValue == "是" || cellValue == "1"
                || cellValue.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    private class SampleRow
    {
        [ExcelColumn("名称", 0)]
        public string Name { get; set; } = string.Empty;

        [ExcelColumn("年龄", 1)]
        public int Age { get; set; }

        [ExcelColumn("高度", 2)]
        public double Height { get; set; }

        [ExcelColumn("启用", 3, ConverterType = typeof(BoolCnConverter))]
        public bool Enabled { get; set; }

        [ExcelColumn("创建时间", 4)]
        public DateTime Created { get; set; }

        [ExcelColumn("忽略列", 5, Ignore = true)]
        public string Ignored { get; set; } = string.Empty;
    }

    private static List<SampleRow> CreateSampleData() => new List<SampleRow>()
    {
        new SampleRow { Name = "设备甲", Age = 3, Height = 1.75, Enabled = true, Created = new DateTime(2026, 12, 8, 13, 30, 5), Ignored = "x" },
        new SampleRow { Name = "设备乙", Age = 0, Height = 0.0, Enabled = false, Created = new DateTime(2026, 1, 1, 0, 0, 1), Ignored = "y" }
    };

    private static void AssertRoundTrip(List<SampleRow> imported)
    {
        Assert.Equal(2, imported.Count);

        Assert.Equal("设备甲", imported[0].Name);
        Assert.Equal(3, imported[0].Age);
        Assert.Equal(1.75, imported[0].Height);
        Assert.True(imported[0].Enabled);
        Assert.Equal(new DateTime(2026, 12, 8, 13, 30, 5), imported[0].Created);
        Assert.Equal(string.Empty, imported[0].Ignored); // Ignore 列不参与导入

        Assert.Equal("设备乙", imported[1].Name);
        Assert.Equal(0, imported[1].Age);
        Assert.False(imported[1].Enabled);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 1), imported[1].Created);
    }

    [Fact]
    public void ExcelHelper_XlsxRoundTrip()
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-excel-{Guid.NewGuid():N}.xlsx");
        try
        {
            ExcelHelper.ExportToExcel(CreateSampleData(), path);
            AssertRoundTrip(ExcelHelper.ImportFromExcel<SampleRow>(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void ExcelHelper_XlsOldFormatRoundTrip()
    {
        // .xls = Excel 97-2003 老版本格式
        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-excel-{Guid.NewGuid():N}.xls");
        try
        {
            ExcelHelper.ExportToExcel(CreateSampleData(), path);
            AssertRoundTrip(ExcelHelper.ImportFromExcel<SampleRow>(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void ExcelHelper_EmptyListExportsHeaderOnly()
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-excel-{Guid.NewGuid():N}.xlsx");
        try
        {
            ExcelHelper.ExportToExcel<SampleRow>(new List<SampleRow>(), path);
            Assert.True(File.Exists(path));
            Assert.Empty(ExcelHelper.ImportFromExcel<SampleRow>(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    public class NaNSampleRow
    {
        [ExcelColumn("浮点", 0)] public float F { get; set; }
        [ExcelColumn("双精度", 1)] public double D { get; set; }
        [ExcelColumn("整数", 2)] public int Ok { get; set; }
    }

    [Fact]
    public void ExcelHelper_NaNAndInfinity_DegradedToString()
    {
        // NaN/±Infinity 写入 xlsx 会产生 Excel 报"文件已损坏"的 <v>NaN</v>，必须降级为文本
        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-excel-{Guid.NewGuid():N}.xlsx");
        try
        {
            var rows = new List<NaNSampleRow>
            {
                new NaNSampleRow { F = float.NaN, D = double.PositiveInfinity, Ok = 1 },
                new NaNSampleRow { F = 1.5f, D = double.NegativeInfinity, Ok = 2 },
            };
            ExcelHelper.ExportToExcel(rows, path); // 不抛异常即通过（xlsx 结构合法）
            Assert.True(File.Exists(path));

            // 回读：降级文本经 Convert 可无损还原（"NaN"/"Infinity" 是 .NET 数值解析的合法输入）
            var back = ExcelHelper.ImportFromExcel<NaNSampleRow>(path);
            Assert.Equal(2, back.Count);
            Assert.Equal(1, back[0].Ok);            // 正常数值保持
            Assert.Equal(2, back[1].Ok);
            Assert.Equal(float.NaN, back[0].F);     // NaN 往返无损
            Assert.Equal(double.PositiveInfinity, back[0].D);
            Assert.Equal(double.NegativeInfinity, back[1].D);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void ExcelHelper_XlsRowLimitThrows()
    {
        var tooMany = new List<SampleRow>(65536);
        for (int i = 0; i < 65536; i++)
            tooMany.Add(new SampleRow());

        Assert.Throws<InvalidOperationException>(
            () => ExcelHelper.ExportToExcel(tooMany, Path.Combine(AppContext.BaseDirectory, "should-not-exist.xls")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "should-not-exist.xls")));
    }

    [Fact]
    public void ExcelHelper_BadCellSkipsValueOnly()
    {
        // 手工构造含非法单元格的文件：年龄列写文本 "abc"，导入时该格跳过（Age 默认 0），其余列正常
        var path = Path.Combine(AppContext.BaseDirectory, $"kaiwu-excel-badcell-{Guid.NewGuid():N}.xlsx");
        try
        {
            var workbook = new NPOI.XSSF.UserModel.XSSFWorkbook();
            var sheet = workbook.CreateSheet("Sheet1");
            var header = sheet.CreateRow(0);
            header.CreateCell(0).SetCellValue("名称");
            header.CreateCell(1).SetCellValue("年龄");
            header.CreateCell(2).SetCellValue("高度");
            var row = sheet.CreateRow(1);
            row.CreateCell(0).SetCellValue("甲");
            row.CreateCell(1).SetCellValue("abc"); // 非法数字
            row.CreateCell(2).SetCellValue(2.5);
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                workbook.Write(fs);

            var imported = ExcelHelper.ImportFromExcel<SampleRow>(path);

            Assert.Single(imported);
            Assert.Equal("甲", imported[0].Name);
            Assert.Equal(0, imported[0].Age);
            Assert.Equal(2.5, imported[0].Height);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
}
