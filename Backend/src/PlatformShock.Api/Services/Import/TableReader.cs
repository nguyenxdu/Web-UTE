using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PlatformShock.Api.Services.Import;

/// <summary>
/// Đọc file bảng (CSV hoặc XLSX) thành danh sách dòng (dòng đầu là tiêu đề).
/// Không dùng thư viện ngoài: CSV theo RFC 4180, XLSX đọc trực tiếp XML trong gói zip.
/// </summary>
public static partial class TableReader
{
    public static List<string[]> Read(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".csv" => ReadCsv(new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true).ReadToEnd()),
            ".xlsx" => ReadXlsx(stream),
            _ => throw new InvalidDataException("Chỉ hỗ trợ file .csv hoặc .xlsx (file .xls cũ vui lòng lưu lại dạng .xlsx)."),
        };
    }

    /// <summary>CSV có hỗ trợ ngoặc kép, dấu phẩy/chấm phẩy (tự nhận diện theo dòng tiêu đề).</summary>
    public static List<string[]> ReadCsv(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var sep = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                if (row.Any(c => c.Length > 0)) rows.Add([.. row]);
                row.Clear();
            }
            else cell.Append(ch);
        }
        row.Add(cell.ToString());
        if (row.Any(c => c.Length > 0)) rows.Add([.. row]);
        return rows;
    }

    /// <summary>Đọc sheet đầu tiên của file .xlsx (shared strings + inline strings + số).</summary>
    public static List<string[]> ReadXlsx(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        var shared = new List<string>();
        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry is not null)
            using (var s = ssEntry.Open())
                shared = XDocument.Load(s).Root!.Elements(ns + "si")
                    .Select(si => string.Concat(si.Descendants(ns + "t").Select(x => x.Value))).ToList();

        var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")
                    ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal))
                    ?? throw new InvalidDataException("File Excel không có sheet dữ liệu.");
        using var ws = sheet.Open();
        var rows = new List<string[]>();
        foreach (var r in XDocument.Load(ws).Descendants(ns + "row"))
        {
            var cells = new SortedDictionary<int, string>();
            foreach (var c in r.Elements(ns + "c"))
            {
                var col = ColumnIndex((string?)c.Attribute("r") ?? "A1");
                var type = (string?)c.Attribute("t");
                var v = c.Element(ns + "v")?.Value ?? "";
                cells[col] = type switch
                {
                    "s" when int.TryParse(v, out var idx) && idx < shared.Count => shared[idx],
                    "inlineStr" => string.Concat(c.Descendants(ns + "t").Select(x => x.Value)),
                    _ => v,
                };
            }
            if (cells.Count == 0) continue;
            var arr = new string[cells.Keys.Max() + 1];
            for (var i = 0; i < arr.Length; i++) arr[i] = cells.GetValueOrDefault(i, "");
            if (arr.Any(x => x.Length > 0)) rows.Add(arr);
        }
        return rows;
    }

    /// <summary>"C12" → 2 (cột 0-based).</summary>
    static int ColumnIndex(string cellRef)
    {
        var letters = LettersRx().Match(cellRef).Value;
        var n = 0;
        foreach (var ch in letters) n = n * 26 + (ch - 'A' + 1);
        return n - 1;
    }

    [GeneratedRegex("^[A-Z]+")]
    private static partial Regex LettersRx();
}
