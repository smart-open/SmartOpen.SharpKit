using System.Text;

namespace SmartOpen.SharpKit.IO;

/// <summary>轻量 CSV 解析/序列化，支持 RFC 4180 引号转义、CRLF/LF 换行。</summary>
public static class CsvHelper
{
    private static readonly char[] SpecialChars = { ',', '"', '\r', '\n' };

    public static List<string[]> Parse(string csv)
    {
        ArgumentNullException.ThrowIfNull(csv);

        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csv.Length; i++)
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
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row.ToArray());
                    row.Clear();
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (field.Length > 0 || row.Count > 0)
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

    /// <summary>序列化为以 LF 分隔的 CSV 文本。</summary>
    public static string Serialize(IEnumerable<IEnumerable<string?>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return string.Join("\n", rows.Select(row => string.Join(",", row.Select(Escape))));
    }
}
