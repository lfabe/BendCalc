using System.Text;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Presentation;

public sealed class ColumnMap : Observable
{
    private string target;
    private readonly Action changed;
    public string Header { get; }
    public string Preview { get; }
    public IReadOnlyList<Choice> Choices { get; }
    public string Warning { get; }
    public string Target
    {
        get => target;
        set
        {
            if (value == null || target == value || !Choices.Any(c => c.Key == value)) return;
            target = value;
            Changed(); changed();
        }
    }
    internal ColumnMap(string header, string preview, string warning, IReadOnlyList<Choice> choices,
        string initial, Action callback)
    {
        Header = header; Preview = preview; Warning = warning; Choices = choices; target = initial; changed = callback;
    }
}

/// <summary>Import never mutates a draft until the caller explicitly accepts a complete, non-conflicting map.</summary>
public sealed class BatchPreview : Observable
{
    private readonly IReadOnlyList<XlsxRow> rows;
    internal BatchPattern Owner { get; }
    public IReadOnlyList<ColumnMap> Map { get; }
    public int Count => rows.Count;
    public bool Valid => Map.Any(c => c.Target != "") &&
        !Map.Any(c => c.Target != "" && c.Warning != "") &&
        !Map.Where(c => c.Target != "").GroupBy(c => c.Target).Any(group => group.Count() > 1);
    public string Status => !Valid
        ? "Назначьте поля без повторений. Столбец с формулой, ошибкой или слишком длинным текстом нельзя применить."
        : $"К добавлению: {Count} строк. Используется столбцов: {Map.Count(c => c.Target != "")} из {Map.Count}.";

    internal BatchPreview(BatchPattern owner, IReadOnlyList<Choice> targets, XlsxTable table, bool header)
    {
        Owner = owner;
        if (table.Rows.Count > BatchWorkspace.MaximumRows + (header ? 1 : 0))
            throw new FormatException($"Импорт ограничен {BatchWorkspace.MaximumRows} строками.");
        rows = table.Rows.Skip(header ? 1 : 0).Where(row => row.Cells.Any(c => c.Kind is not XlsxCellKind.Blank)).ToArray();
        if (rows.Count == 0) throw new FormatException("Нет строк для добавления.");
        var source = table.Rows.SelectMany(r => r.Cells).ToLookup(c => c.Column);
        var choices = new List<Choice> { new("", "Не переносить") };
        choices.AddRange(targets);
        var mapping = new List<ColumnMap>();
        var first = header ? table.Rows[0].Cells.ToDictionary(x => x.Column) : [];
        var firstRows = rows.Take(3).Select(r => r.Cells.ToDictionary(c => c.Column)).ToArray();
        int width = source.Max(x => x.Key);
        if (width is < 1 or > 512) throw new FormatException("Недопустимая ширина таблицы.");
        for (int index = 1; index <= width; index++)
        {
            var title = first.TryGetValue(index, out var h) ? h.Value?.Trim() : null;
            var match = targets.FirstOrDefault(c => c.Key == title ||
                (c.Key.StartsWith('$') && string.Equals(c.Name, title, StringComparison.OrdinalIgnoreCase)));
            string peek = string.Join("  /  ", firstRows.Select(r =>
                r.TryGetValue(index, out var cell) ? PreviewText(cell) : "—"));
            string issue = source[index].Any(c => c.Kind == XlsxCellKind.FormulaOmitted)
                ? "Формула пропущена. Нужны значения, а не формулы."
                : source[index].Any(c => c.Kind == XlsxCellKind.Error) ? "В ячейке ошибка книги."
                : source[index].Any(c => c.Value?.Length > 512) ? "Есть ячейка длиннее 512 знаков." : "";
            mapping.Add(new(index + ". " + (string.IsNullOrEmpty(title) ? "Без названия" : title[..Math.Min(title.Length, 70)]),
                peek, issue, choices, match?.Key ?? "", Refresh));
        }
        Map = mapping;
    }
    private void Refresh() { Changed(nameof(Valid)); Changed(nameof(Status)); }
    private static string PreviewText(XlsxCell cell) => cell.Kind switch
    {
        XlsxCellKind.FormulaOmitted => "[формула]", XlsxCellKind.Error => "[ошибка]",
        _ => cell.Value is { } s ? s[..Math.Min(40, s.Length)] : "—"
    };
    internal IReadOnlyList<BatchInput> MakeRows()
    {
        if (!Valid) throw new InvalidOperationException(Status);
        var result = new List<BatchInput>();
        foreach (var row in rows)
        {
            var item = BatchInput.New();
            var dictionary = row.Cells.ToDictionary(c => c.Column);
            for (int i = 0; i < Map.Count; i++)
            {
                var destination = Map[i].Target;
                if (destination == "") continue;
                var value = dictionary.TryGetValue(i + 1, out var cell) ? cell.Value ?? "" : "";
                item = item.With(destination, value);
            }
            result.Add(item);
        }
        return result;
    }
}

internal static class TabSeparated
{
    public static XlsxTable Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 2_000_000)
            throw new FormatException("Пустой буфер или больше двух миллионов символов.");
        var text = raw.ReplaceLineEndings("\n");
        var output = new List<XlsxRow>();
        var line = new List<XlsxCell>();
        var cell = new StringBuilder();
        bool quoted = false, closed = false;
        void CompleteField()
        {
            if (line.Count >= 512) throw new FormatException("В строке больше 512 колонок.");
            line.Add(new(line.Count + 1, cell.Length == 0 ? XlsxCellKind.Blank : XlsxCellKind.Text, cell.ToString()));
            cell.Clear();
            closed = false;
        }
        void CompleteLine()
        {
            CompleteField();
            if (output.Count >= BatchWorkspace.MaximumRows + 1) throw new FormatException("Слишком много строк в буфере.");
            output.Add(new(output.Count + 1, line));
            line = [];
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else { closed = true; quoted = false; }
            }
            else if (c == '\t') CompleteField();
            else if (c == '\n') CompleteLine();
            else if (closed) throw new FormatException("После кавычек ожидается конец ячейки.");
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (char.IsControl(c)) throw new FormatException("В буфере есть управляющий символ.");
            else cell.Append(c);
        }
        if (quoted) throw new FormatException("Незакрытые кавычки в буфере.");
        if (line.Count > 0 || cell.Length > 0 || closed) CompleteLine();
        return new("Буфер", output);
    }
}
