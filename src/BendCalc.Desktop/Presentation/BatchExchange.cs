using System.Globalization;
using BendCalc.Calculations;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Presentation;

public sealed partial class BatchWorkspace
{
    public BatchPreview PreviewText(string text, bool header) => PreviewSheet(TabSeparated.Parse(text), header);
    public BatchPreview PreviewSheet(XlsxTable table, bool header) => new(Pattern, Targets, table, header);
    public void Append(BatchPreview preview)
    {
        if (!ReferenceEquals(Pattern, preview.Owner)) throw new InvalidOperationException("Схема изменилась. Сопоставьте столбцы заново.");
        AddRows(preview.MakeRows());
    }

    public void WriteCsv(string file) => CsvExport.WriteNew(file, Headers(), Values());
    public void WriteBook(string file) => XlsxExchange.WriteNew(file, "Исполнения", Headers(), Values());

    private IReadOnlyList<string> Headers()
    {
        List<string> headers = ["Обозначение", "Исполнение", "Наименование", "Примечание", "Количество", "Шаблон",
            "Версия", "Размерная база", "Вариант", "Материал", "Состояние", "Источник", "Редакция", "Методика",
            "Результат", "Ось, мм", "Припуски, мм", "Поправка, мм", "Заготовка, мм", "Деталь, кг", "Заготовка, кг",
            "Диагностика"];
        foreach (var col in Columns)
            headers.AddRange([col.Key, col.Key + " · общее", col.Key + " · источник", col.Header]);
        for (int i = 0; i < Pattern.Blank.Rows.Length; i++) headers.Add($"a{i + 1} · основание и операция");
        return headers;
    }

    private IEnumerable<IReadOnlyList<CsvValue>> Values()
    {
        static CsvValue Text(string s) => CsvValue.Text(s);
        static CsvValue Number(double? value)
        {
            if (!value.HasValue) return Text("");
            var raw = value.Value.ToString("R", CultureInfo.InvariantCulture);
            if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) &&
                double.Parse(exact.ToString("G29", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) == value)
                return CsvValue.Number(exact);
            return Text(raw);
        }
        var shape = Pattern.Shape;
        var material = Pattern.Blank;
        var selected = material.Material is "linear" or "density";
        string Metadata(string key) => selected ? material.Custom[key] : "";
        foreach (var row in Rows)
        {
            var b = row.Blank;
            List<CsvValue> data = [
                Text(row.Designation), Text(row.Number), Text(row.Name), Text(row.Note),
                int.TryParse(row.Quantity, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count > 0
                    ? CsvValue.Number(count) : Text(row.Quantity),
                Text(shape.Id!), Text(shape.Version), Text(shape.Basis), Text(shape.Variant ?? ""),
                Text(MaterialName()), Text(material.Published?.State ?? Metadata("state")),
                Text(material.Published?.Source ?? Metadata("source")), Text(material.Published?.Version ?? Metadata("version")),
                Text(BlankCalculator.Method.Id + "/" + BlankCalculator.Method.Version), Text(row.Status),
                Number(row.Drawing.Model?.Length), Number(b?.AllowanceTotalMm),
                b?.TechnicalCorrectionMm != null ? Number(b.TechnicalCorrectionMm) : Text("Не учтена"),
                Number(row.IsValid ? b?.BlankLengthMm : null), Number(b?.ProductMassKg),
                Number(row.IsValid ? b?.BlankMassKg : null), Text(string.Join("\n", row.Notices.Select(d => d.FullText)))
            ];
            foreach (var f in Columns)
            {
                var origin = row.Raw(f.Key);
                data.Add(Text(origin == "" ? Pattern.Common[f.Key] : origin));
                data.Add(Text(Pattern.Common[f.Key]));
                data.Add(Text(origin == "" ? "общее" : "строка"));
                data.Add(Number(row.Resolved.TryGetValue(f.Key, out double v) ? v : null));
            }
            foreach (var a in Pattern.Blank.Rows) data.Add(Text($"{a.Id} · {a.Purpose} · {a.Basis} · {a.Operation}"));
            yield return data;
        }
    }
}
