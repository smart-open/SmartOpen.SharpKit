using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using KaiWu.Toolkit.Helpers;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace KaiWu.Toolkit.Excel
{
/// <summary>
/// 基于 NPOI 的 Excel 导入导出帮助类（反射 + 列特性声明式映射）。
/// <para>按扩展名自动选择格式：<c>.xls</c> = Excel 97-2003（老版本，HSSF，单表上限 65536 行），
/// 其余扩展名按 <c>.xlsx</c>（XSSF）处理；导入用 WorkbookFactory 自动识别新老格式。</para>
/// </summary>
public static class ExcelHelper
{
    /// <summary>Excel 97-2003（.xls）单张工作表的最大行数（含表头）。</summary>
    public const int XlsMaxRowCount = 65536;

    private static readonly ConcurrentDictionary<Type, IExcelValueConverter> ConverterCache = new ConcurrentDictionary<Type, IExcelValueConverter>();

    // 按类型缓存「属性 + 列特性」有序数组：避免每格导出/导入重复反射取特性（6 万行 × 20 列 = 百万次查找）
    private static readonly ConcurrentDictionary<Type, (PropertyInfo Prop, ExcelColumnAttribute Attr)[]> ColumnCache = new ConcurrentDictionary<Type, (PropertyInfo Prop, ExcelColumnAttribute Attr)[]>();

    #region 导出 (List<T> -> Excel)

    /// <summary>
    /// 导出 List&lt;T&gt; 到 Excel 文件：扩展名为 .xls 时写入 Excel 97-2003 老格式，否则写 .xlsx。
    /// 数据为空时也会写出仅有表头的文件；目录不存在时自动创建。
    /// </summary>
    public static void ExportToExcel<T>(List<T>? dataList, string filePath, string sheetName = "Sheet1")
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("参数不能为空或空白。", nameof(filePath));

        bool isXls = Path.GetExtension(filePath).Equals(".xls", StringComparison.OrdinalIgnoreCase);
        if (isXls && dataList != null && dataList.Count > 0 && dataList.Count + 1 > XlsMaxRowCount)
            throw new InvalidOperationException(
                $".xls（Excel 97-2003）单表最多 {XlsMaxRowCount} 行（含表头），当前 {dataList.Count + 1} 行；请改用 .xlsx 或分批导出。");

        IWorkbook workbook = isXls ? (IWorkbook)new HSSFWorkbook() : (IWorkbook)new XSSFWorkbook();
        var closed = false;
        try
        {
            ISheet sheet = workbook.CreateSheet(SanitizeSheetName(sheetName));
            var props = GetColumns<T>();

            // 日期列样式（每个工作簿只创建一次，避免样式数量超限）
            ICellStyle? dateStyle = null;
            ICellStyle EnsureDateStyle()
            {
                if (dateStyle is null)
                {
                    dateStyle = workbook.CreateCellStyle();
                    dateStyle.DataFormat = workbook.CreateDataFormat().GetFormat("yyyy-MM-dd HH:mm:ss");
                }
                return dateStyle;
            }

            int rowIndex = 0;

            // 1. 表头
            if (props.Length > 0)
            {
                IRow headerRow = sheet.CreateRow(rowIndex++);
                for (int i = 0; i < props.Length; i++)
                    headerRow.CreateCell(i).SetCellValue(props[i].Attr.HeaderName);
            }

            // 2. 数据行（触发列转换器）
            if (dataList != null)
            {
                foreach (var item in dataList)
                {
                    IRow row = sheet.CreateRow(rowIndex++);
                    for (int colIndex = 0; colIndex < props.Length; colIndex++)
                    {
                        var (prop, attr) = props[colIndex];
                        var value = prop.GetValue(item);

                        if (attr.ConverterType != null)
                            value = GetConverter(attr.ConverterType).ConvertToExcel(value);

                        SetCellValue(row.CreateCell(colIndex), value, EnsureDateStyle());
                    }
                }
            }

            EnsureDirectory(filePath);
            using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write);
            workbook.Write(fs);
            workbook.Close(); // NPOI 的 OPCPackage/zip 部件需显式释放；先 Close 再释放底层流（顺序不能反）
            closed = true;
        }
        finally
        {
            if (!closed)
            {
                // 异常路径兜底：Close 自身失败（NPOI 流已损坏）不得掩盖原始异常丢失根因
                try { workbook.Close(); }
                catch (Exception closeEx) { System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit Excel 兜底 Close 失败: {closeEx.Message}"); }
            }
        }
    }

    #endregion

    #region 导入 (Excel -> List<T>)

    /// <summary>
    /// 从 Excel 文件导入 List&lt;T&gt;：自动识别 .xls（Excel 97-2003）与 .xlsx；
    /// 表头按列特性名（忽略大小写）映射；单格解析失败只跳过该格，不中断整批导入。
    /// </summary>
    public static List<T> ImportFromExcel<T>(string filePath, string? sheetName = null) where T : new()
    {
        var result = new List<T>();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return result;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
        IWorkbook workbook = WorkbookFactory.Create(fs); // 自动识别 .xls / .xlsx
        try
        {
            ISheet sheet = string.IsNullOrWhiteSpace(sheetName)
                ? workbook.GetSheetAt(0)
                : workbook.GetSheet(sheetName);
            if (sheet is null)
                return result;

            var props = GetColumns<T>();

            // 1. 解析表头，建立 Excel 列索引与 C# 属性的映射
            IRow? headerRow = sheet.GetRow(0);
            if (headerRow is null)
                return result;

            var colIndexMap = new Dictionary<int, (PropertyInfo Prop, ExcelColumnAttribute Attr)>();
            for (int i = 0; i < headerRow.LastCellNum; i++)
            {
                ICell? headerCell = headerRow.GetCell(i); // 表头中间可有缺失单元格（LastCellNum 只代表"最后有内容的列+1"）
                if (headerCell is null)
                    continue;

                string headerName = GetCellStringValue(headerCell).Trim();
                if (string.IsNullOrWhiteSpace(headerName))
                    continue;

                var match = props.FirstOrDefault(p =>
                    string.Equals(p.Attr.HeaderName, headerName, StringComparison.OrdinalIgnoreCase));
                if (match.Prop != null)
                    colIndexMap[i] = match;
            }

            // 2. 遍历数据行
            for (int rowIndex = 1; rowIndex <= sheet.LastRowNum; rowIndex++)
            {
                IRow? row = sheet.GetRow(rowIndex);
                if (row is null)
                    continue;

                var item = new T();
                var hasValue = false; // 过滤带格式的"幽灵行"（全空但被样式/格式标记的行）

                foreach (var kvp in colIndexMap)
                {
                    ICell? cell = row.GetCell(kvp.Key);
                    if (cell is null)
                        continue;

                    try
                    {
                        string cellValue = GetCellStringValue(cell);
                        if (!string.IsNullOrWhiteSpace(cellValue))
                            hasValue = true;

                        var (prop, attr) = kvp.Value;
                        object? finalValue = attr.ConverterType != null
                            ? GetConverter(attr.ConverterType).ConvertToModel(cellValue)
                            : ConvertValue(cellValue, prop.PropertyType);

                        if (finalValue != null)
                            prop.SetValue(item, finalValue);
                    }
                    catch
                    {
                        // 单格解析失败只跳过该格；类库不写控制台，需要诊断请在外层捕获或记录日志。
                    }
                }

                if (hasValue)
                    result.Add(item);
            }
            return result;
        }
        finally
        {
            // 兜底 Close 自身失败不得掩盖导入原始异常
            try { workbook.Close(); }
            catch (Exception closeEx) { System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit Excel 兜底 Close 失败: {closeEx.Message}"); }
        }
    }

    #endregion

    #region 私有辅助方法

    /// <summary>按类型缓存「属性 + 列特性」有序数组（Order 排序，忽略 Ignore 列）。</summary>
    private static (PropertyInfo Prop, ExcelColumnAttribute Attr)[] GetColumns<T>()
        => ColumnCache.GetOrAdd(typeof(T), t => t.GetProperties()
            .Select(p => (Prop: p, Attr: p.GetCustomAttribute<ExcelColumnAttribute>()))
            .Where(x => x.Attr != null && !x.Attr.Ignore)
            .OrderBy(x => x.Attr!.Order)
            .Select(x => (Prop: x.Prop, Attr: x.Attr!))
            .ToArray());

    private static IExcelValueConverter GetConverter(Type converterType)
        => ConverterCache.GetOrAdd(converterType,
            t => (IExcelValueConverter)Activator.CreateInstance(t)!);

    /// <summary>Excel 工作表名不允许的字符：: \ / ? * [ ]，且最长 31 字符。</summary>
    private static string SanitizeSheetName(string? sheetName)
    {
        var name = string.IsNullOrWhiteSpace(sheetName) ? "Sheet1" : sheetName!.Trim(); // C# 8 流分析局限
        foreach (var c in new[] { ':', '\\', '/', '?', '*', '[', ']' })
            name = name.Replace(c, '_');
        return name.Length > 31 ? name.Substring(0, 31) : name;
    }

    private static void SetCellValue(ICell cell, object? value, ICellStyle? dateStyle)
    {
        switch (value)
        {
            case null:
                break;
            case DateTime dt:
                cell.SetCellValue(dt);
                if (dateStyle != null)
                    cell.CellStyle = dateStyle;
                break;
            case bool b:
                cell.SetCellValue(b);
                break;
            case ulong ul when ul > 9_007_199_254_740_991: // > 2^53 经 double 会丢精度 → 按字符串写出
                cell.SetCellValue(ul.ToString(CultureInfo.InvariantCulture));
                break;
            case decimal d when Math.Abs(d) > 9_007_199_254_740_991m: // decimal 同样受 2^53 精度限制（金额/编码类大数场景）
                cell.SetCellValue(d.ToString(CultureInfo.InvariantCulture));
                break;
            case sbyte _:
            case byte _:
            case short _:
            case ushort _:
            case int _:
            case uint _:
            case long _:
            case ulong _:
                cell.SetCellValue(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                break;
            case float _:
            case double _:
            case decimal _:
            {
                // NaN/±Infinity 写入 xlsx 产生 <v>NaN</v>，Excel 打开报"文件已损坏"——降级为文本
                // （PLC 报文解析出的非法浮点可直接进入导出）；超 Excel 上限 ±9.99E307 同理
                var d = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d) > 9.99E307)
                    cell.SetCellValue(d.ToString(CultureInfo.InvariantCulture));
                else
                    cell.SetCellValue(d);
                break;
            }
            default:
                cell.SetCellValue(value.ToString());
                break;
        }
    }

    private static string GetCellStringValue(ICell cell)
    {
        // 公式单元格取缓存的计算结果，而不是公式本身
        var cellType = cell.CellType == CellType.Formula
            ? cell.CachedFormulaResultType
            : cell.CellType;

        switch (cellType)
        {
            case CellType.String:
                return cell.StringCellValue ?? string.Empty;
            case CellType.Numeric:
                if (DateUtil.IsCellDateFormatted(cell))
                    return cell.DateCellValue?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                           ?? string.Empty;
                return cell.NumericCellValue.ToString(CultureInfo.InvariantCulture);
            case CellType.Boolean:
                return cell.BooleanCellValue.ToString();
            default:
                return cell.ToString() ?? string.Empty;
        }
    }

    /// <summary>
    /// 基础类型转换兜底；统一委托 <see cref="ObjectConverterHelper.ConvertFromString"/>。
    /// 空单元格：可空值类型返回 null（保持"空"语义，不写成 0/false），非可空值类型返回默认实例。
    /// </summary>
    private static object? ConvertValue(string cellValue, Type targetType)
    {
        var isNullable = Nullable.GetUnderlyingType(targetType) != null;
        var target = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (string.IsNullOrWhiteSpace(cellValue))
        {
            if (!target.IsValueType)
                return null;
            return isNullable ? null : Activator.CreateInstance(target); // int? 空格 → null（而非 0）
        }

        var converted = ObjectConverterHelper.ConvertFromString(cellValue, target);
        if (converted != null)
            return converted;

        if (!target.IsValueType)
            return null;
        return isNullable ? null : Activator.CreateInstance(target);
    }

    private static void EnsureDirectory(string filePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
    }

    #endregion
}

/// <summary>标记 Excel 列的特性。</summary>
[AttributeUsage(AttributeTargets.Property)]
public class ExcelColumnAttribute : Attribute
{
    /// <summary>Excel 表头名称。</summary>
    public string HeaderName { get; }

    /// <summary>列排序（小的在前）。</summary>
    public int Order { get; set; }

    /// <summary>是否忽略该列。</summary>
    public bool Ignore { get; set; }

    /// <summary>自定义值转换器类型（须实现 <see cref="IExcelValueConverter"/>）。</summary>
    public Type? ConverterType { get; set; }

    public ExcelColumnAttribute(string headerName, int order = 0)
    {
        HeaderName = headerName;
        Order = order;
    }
}

/// <summary>
/// 值转换器接口（用于处理复杂的导入导出格式化，例如 true ↔ "是"）。
/// 实现类必须有无参构造函数。
/// </summary>
public interface IExcelValueConverter
{
    /// <summary>导出时：C# 对象的值 → Excel 单元格的值。</summary>
    object? ConvertToExcel(object? value);

    /// <summary>导入时：Excel 单元格的字符串值 → C# 对象的值。</summary>
    object? ConvertToModel(string cellValue);
}
}
