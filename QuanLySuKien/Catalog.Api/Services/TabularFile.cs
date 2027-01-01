using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using EventTicketing.Shared.Web;

namespace Catalog.Api.Services;

/// <summary>Đọc và ghi file bảng tính: CSV (UTF-8) và Excel (.xlsx).</summary>
public static class TabularFile
{
    public const int MaxRows = 500;

    public class Row
    {
        public int Number { get; init; }   // số dòng trong file, dòng 1 là tiêu đề nên dữ liệu bắt đầu từ 2
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string Get(string key) => Values.TryGetValue(key, out var v) ? v.Trim() : "";
    }

    public class Table
    {
        public List<string> Headers { get; } = new();
        public List<Row> Rows { get; } = new();
    }

    // ==================== Đọc ====================
    public static Table Read(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var table = ext switch
        {
            ".csv" => ReadCsv(stream),
            ".xlsx" => ReadXlsx(stream),
            _ => throw new BadRequestApiException("Chỉ nhận file .xlsx hoặc .csv.")
        };
        if (table.Rows.Count > MaxRows)
            throw new BadRequestApiException($"File có quá {MaxRows} dòng dữ liệu. Hãy chia nhỏ file rồi nhập lại.");
        return table;
    }

    private static Table ReadXlsx(Stream stream)
    {
        var table = new Table();
        try
        {
            using var wb = new XLWorkbook(stream);
            var ws = wb.Worksheets.First();
            var used = ws.RangeUsed();
            if (used is null) return table;

            var firstRow = used.FirstRow().RowNumber();
            var firstCol = used.FirstColumn().ColumnNumber();
            var lastCol = used.LastColumn().ColumnNumber();
            var lastRow = used.LastRow().RowNumber();

            for (var c = firstCol; c <= lastCol; c++) table.Headers.Add(ws.Cell(firstRow, c).GetString().Trim());

            for (var r = firstRow + 1; r <= lastRow; r++)
            {
                var row = new Row { Number = r - firstRow + 1 };
                var any = false;
                for (var c = firstCol; c <= lastCol; c++)
                {
                    var cell = ws.Cell(r, c);
                    var text = cell.DataType == XLDataType.DateTime
                        ? cell.GetDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                        : cell.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) any = true;
                    var header = table.Headers[c - firstCol];
                    if (header.Length > 0) row.Values[header] = text;
                }
                if (any) table.Rows.Add(row);
            }
        }
        catch (BadRequestApiException) { throw; }
        catch (Exception)
        {
            throw new BadRequestApiException("Không đọc được file Excel. Hãy kiểm tra file có phải .xlsx hợp lệ không.");
        }
        return table;
    }

    private static Table ReadCsv(Stream stream)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        var table = new Table();
        var lines = ParseCsv(text);
        if (lines.Count == 0) return table;

        table.Headers.AddRange(lines[0].Select(h => h.Trim()));
        for (var i = 1; i < lines.Count; i++)
        {
            if (lines[i].All(string.IsNullOrWhiteSpace)) continue;
            var row = new Row { Number = i + 1 };
            for (var c = 0; c < table.Headers.Count && c < lines[i].Count; c++)
                if (table.Headers[c].Length > 0) row.Values[table.Headers[c]] = lines[i][c];
            table.Rows.Add(row);
        }
        return table;
    }

    /// <summary>Tách CSV: hỗ trợ dấu phẩy hoặc chấm phẩy, ô có ngoặc kép, xuống dòng trong ô.</summary>
    private static List<List<string>> ParseCsv(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var delimiter = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';

        var result = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') inQuotes = false;
                else cell.Append(ch);
            }
            else if (ch == '"') inQuotes = true;
            else if (ch == delimiter) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\r') { /* bỏ qua */ }
            else if (ch == '\n') { row.Add(cell.ToString()); cell.Clear(); result.Add(row); row = new List<string>(); }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); result.Add(row); }
        return result;
    }

    // ==================== Ghi ====================
    /// <summary>
    /// Chống "CSV injection": ô văn bản bắt đầu bằng = + - @ sẽ bị Excel hiểu là công thức,
    /// nên thêm dấu nháy đơn phía trước.
    /// </summary>
    private static string Safe(string s) => s.Length > 0 && "=+-@\t\r".Contains(s[0]) ? "'" + s : s;

    private static string Format(object? v) => v switch
    {
        null => "",
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Safe(v.ToString() ?? "")
    };

    public static byte[] WriteCsv(string[] headers, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Quote)));
        foreach (var r in rows) sb.AppendLine(string.Join(",", r.Select(v => Quote(Format(v)))));
        // BOM để Excel mở file CSV hiển thị đúng tiếng Việt
        return new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    public static byte[] WriteXlsx(string sheetName, string[] headers, IEnumerable<object?[]> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(sheetName);
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        ws.Row(1).Style.Font.Bold = true;

        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = ws.Cell(r, c + 1);
                switch (row[c])
                {
                    case null: break;
                    case int i: cell.Value = i; break;
                    case long l: cell.Value = (double)l; break;
                    case decimal m: cell.Value = (double)m; break;
                    default: cell.Value = Format(row[c]); break;
                }
            }
            r++;
        }
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
