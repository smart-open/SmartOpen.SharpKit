#if WINDOWS
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Reflection;
using System.Text;
using KaiWu.Toolkit.IO;

namespace KaiWu.Toolkit.WinForms
{
/// <summary>
/// DataGridView 辅助扩展：导出 CSV（复用 CsvHelper，RFC 4180）、智能列宽、
/// 双击复制单元格、双缓冲防闪烁。
/// </summary>
public static class DataGridViewExtensions
{
    /// <summary>
    /// 导出为 CSV 文件（写出所有列或仅可见列，表头取 HeaderText，空单元格写空串）。
    /// 文件带 UTF-8 BOM，Excel 双击打开不乱码；
    /// 字段经 <see cref="CsvHelper.EscapeSafe"/> 转义并做公式注入防护（以 = + - @ 开头的字段前置单引号）。
    /// </summary>
    public static bool ExportToCsv(this DataGridView grid, string filePath, bool onlyVisibleColumns = true)
    {
        if (grid is null) throw new ArgumentNullException(nameof(grid));
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("导出路径不能为空。", nameof(filePath));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!); // 目录不存在自动创建（与 ExcelHelper 导出语义一致）
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit 导出目录创建失败: {ex}");
            return false;
        }

        try
        {
            var sb = new StringBuilder();
            var columns = grid.Columns.Cast<DataGridViewColumn>()
                .Where(c => !onlyVisibleColumns || c.Visible)
                .OrderBy(c => c.DisplayIndex)
                .ToList();

            sb.AppendLine(string.Join(",", columns.Select(c => CsvHelper.EscapeSafe(c.HeaderText))));

            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow)
                    continue;
                sb.AppendLine(string.Join(",", columns.Select(c =>
                    CsvHelper.EscapeSafe(row.Cells[c.Index].FormattedValue?.ToString() ?? string.Empty))));
            }

            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return true;
        }
        catch (Exception ex)
        {
            // 路径非法/被占用等，Try 语义；写 Trace 保留诊断出口（否则导出失败无迹可循）
            System.Diagnostics.Trace.WriteLine($"KaiWu.Toolkit DataGridView 导出 CSV 失败: {ex}");
            return false;
        }
    }

    /// <summary>智能列宽：按内容自适应，超宽列截断到 maxWidth（避免一个长字段撑爆表格）。</summary>
    public static void AutoSizeColumnsSmart(this DataGridView grid, int maxWidth = 300)
    {
        if (grid is null) throw new ArgumentNullException(nameof(grid));
        if (maxWidth < 16)
            maxWidth = 16; // 下限防呆：低于 MinimumWidth 默认值时 column.Width 赋值会抛越界异常
        grid.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
        foreach (DataGridViewColumn column in grid.Columns)
        {
            if (column.Width > maxWidth)
                column.Width = Math.Max(maxWidth, column.MinimumWidth); // 调用方设过更大 MinimumWidth 时以它为准，防赋值越界
        }
    }

    /// <summary>启用双击单元格复制内容到剪贴板（需要 STA 线程，窗体场景默认满足）。</summary>
    public static void EnableCopyOnDoubleClick(this DataGridView grid)
    {
        if (grid is null) throw new ArgumentNullException(nameof(grid));
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0)
                return;
            var text = grid[e.ColumnIndex, e.RowIndex].FormattedValue?.ToString();
            if (string.IsNullOrEmpty(text))
                return;
            try
            {
                Clipboard.SetText(text);
            }
            catch
            {
                // 剪贴板被占用时静默跳过。
            }
        };
    }

    /// <summary>开启双缓冲（大数据量滚动防闪烁；通过反射设置受保护属性）。</summary>
    public static void EnableDoubleBuffering(this DataGridView grid)
    {
        if (grid is null) throw new ArgumentNullException(nameof(grid));
        typeof(DataGridView)
            .GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(grid, true);
    }
}
}
#endif
