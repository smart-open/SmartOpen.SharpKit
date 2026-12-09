using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace KaiWu.Toolkit.IO
{
/// <summary>轻量 CSV 解析/序列化，支持 RFC 4180 引号转义、CRLF/LF 换行。</summary>
public static class CsvHelper
{
    private static readonly char[] SpecialChars = { ',', '"', '\r', '\n' };

    public static List<string[]> Parse(string csv)
    {
        if (csv is null) throw new ArgumentNullException(nameof(csv));

        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var sawQuote = false; // 本行是否出现过引号开字段（用于保留仅含 "" 空字段的行）

        var start = 0;
        if (csv.Length > 0 && csv[0] == '\uFEFF')
            start = 1; // 剥离 UTF-8 BOM（Excel/记事本导出的 CSV 极常见），否则首个表头带 BOM 导致映射失败

        for (var i = start; i < csv.Length; i++)
        {
            var c = csv[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"' when field.Length == 0:
                    inQuotes = true;
                    sawQuote = true;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    if (i + 1 < csv.Length && csv[i + 1] == '\n')
                        i++;
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row.ToArray());
                    row.Clear();
                    sawQuote = false; // 行已收尾，引号标志只对当前行生效
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row.ToArray());
                    row.Clear();
                    sawQuote = false;
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        // 收尾：仅含空引号字段（""）的输入 field/row 均为空，但该行合法，须凭"出现过引号"标志保留
        if (field.Length > 0 || row.Count > 0 || sawQuote)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }

        return rows;
    }

    /// <summary>按需要为字段加引号，内部引号翻倍。</summary>
    public static string Escape(string? value)
    {
        if (value is null)
            return string.Empty;

        return value.IndexOfAny(SpecialChars) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    /// <summary>
    /// 同 <see cref="Escape"/>，并做 CSV 公式注入（Formula Injection）防护：
    /// 以 = + - @ 或 Tab 开头的字段前置单引号，防止 Excel/WPS 打开时被当作公式执行
    /// （如 <c>=cmd|'/C calc'!A0</c>）。导出的数据来自不可控来源（现场输入、设备报文）时建议启用。
    /// </summary>
    public static string EscapeSafe(string? value)
    {
        if (value is null)
            return string.Empty;

        if (value.Length > 0 && ("=+-@\t\r\n".IndexOf(value[0]) >= 0))
            value = "'" + value;

        return Escape(value);
    }

    /// <summary>序列化为以 LF 分隔的 CSV 文本（row 为 null 的行按空行输出，不抛 NRE）。</summary>
    public static string Serialize(IEnumerable<IEnumerable<string?>?> rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        return string.Join("\n", rows.Select(row => string.Join(",", (row ?? Enumerable.Empty<string?>()).Select(Escape))));
    }
}
}
