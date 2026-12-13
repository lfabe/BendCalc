using System.Globalization;
using System.Text;

namespace BendCalc.Infrastructure.Export;

public readonly struct CsvValue
{
    private readonly string? _text;
    private readonly decimal? _number;
    private CsvValue(string? text, decimal? number) { _text = text; _number = number; }
    public static CsvValue Text(string value) => new(value ?? throw new ArgumentNullException(nameof(value)), null);
    public static CsvValue Number(decimal value) => new(null, value);
    internal bool IsNumber => _number.HasValue;
    internal string Raw => _number?.ToString("G29", CultureInfo.InvariantCulture) ?? _text ?? "";
    internal string Render() => _number?.ToString("G29", CultureInfo.InvariantCulture) ?? CsvExport.SafeText(_text ?? "");
}

/// <summary>Comma-delimited UTF-8 CSV. Formula-like text is not written as a spreadsheet formula.</summary>
public static class CsvExport
{
    private const int MaxColumns = 512;
    private const int MaxRows = 100_000;
    private const int MaxChars = 32 * 1024 * 1024;

    public static string Render(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<CsvValue>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        if (headers.Count is < 1 or > MaxColumns) throw new ArgumentException("Недопустимое число столбцов.", nameof(headers));
        var result = new StringBuilder();
        AppendLine(result, headers.Select(h => SafeText(h ?? throw new ArgumentException("Отсутствует заголовок.", nameof(headers)))));
        var rowCount = 0;
        foreach (var row in rows)
        {
            if (++rowCount > MaxRows) throw new ArgumentException("Превышено число строк.", nameof(rows));
            if (row is null || row.Count != headers.Count) throw new ArgumentException("Число полей строки не совпадает с заголовком.", nameof(rows));
            AppendLine(result, row.Select(x => x.Render()));
        }
        return result.ToString();
    }

    public static void WriteNew(string path, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<CsvValue>> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ".csv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Ожидалось расширение .csv.", nameof(path));
        var value = Render(headers, rows);
        var temp = Path.Combine(Path.GetDirectoryName(full)!, "." + Guid.NewGuid().ToString("N") + ".csv.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true, true), leaveOpen: true))
                    writer.Write(value);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, full, overwrite: false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static string SafeText(string value)
    {
        if (value.Any(c => char.IsControl(c) && c is not ('\t' or '\n' or '\r')))
            throw new ArgumentException("В тексте есть недопустимый управляющий символ.");
        var start = 0;
        while (start < value.Length && (char.IsWhiteSpace(value[start]) ||
            char.GetUnicodeCategory(value[start]) == UnicodeCategory.Format)) start++;
        var span = value.AsSpan(start);
        if ((value.Length > 0 && value[0] is '\t' or '\r' or '\n') ||
            span.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) ||
            (span.Length > 0 && span[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' or '−'))
            return "'" + value;
        return value;
    }

    private static void AppendLine(StringBuilder output, IEnumerable<string> cells)
    {
        var first = true;
        foreach (var cell in cells)
        {
            if (!first) output.Append(',');
            first = false;
            if (cell.IndexOfAny([',', ';', '"', '\t', '\r', '\n']) >= 0)
                output.Append('"').Append(cell.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
            else
                output.Append(cell);
            if (output.Length > MaxChars) throw new ArgumentException("Превышен допустимый размер CSV.");
        }
        output.Append("\r\n");
    }
}
