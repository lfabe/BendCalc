using BendCalc.Calculations;
using BendCalc.Infrastructure.Export;
using BendCalc.Spatial;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public sealed partial class TubeWorkspace
{
    internal const string Method = "tube.spatial";
    private const string Construction = "Положение задают начало P, касательная T и нормаль N плоскости. " +
        "Разворот β вращает N вокруг текущей T до гиба. Поворот α вращает касательную вокруг полученной нормали по правилу правой руки. " +
        "Прямые — между касаниями, радиусы — по оси.";
    private const string Margin = "Участки сравниваются по консервативным габаритам. Перекрытие габаритов не доказывает пересечение материала. " +
        "Профиль проверяется в описанном цилиндре.";
    public string Guidance => Construction + "\n" + Margin + "\n" + Scope;
    private static string Value(double? number, string unit = "мм") =>
        number is double n ? Raw(n) + " " + unit : "Нет результата";
    private static string Property(Field f) => string.IsNullOrWhiteSpace(f.Text) ? "Не задано" : (f.Text + " " + f.Unit).TrimEnd();

    public SheetPreview Sheet()
    {
        var identity = draft.Identity ?? new ReportIdentity("", "Труба", "", "", "");
        List<ReportItem> inputs = [new("Сечение", SectionNote), new("Ориентация", OrientationText)];
        inputs.AddRange(FrameFields.Concat(SectionFields).Select(f => new ReportItem(f.Label, Property(f))));
        foreach (var entry in draft.Links)
        {
            static string ShowDraft(string s, string unit) => string.IsNullOrWhiteSpace(s) ? "не задано" : s + unit;
            inputs.Add(new(entry.Id, entry.IsArc
                ? $"Rоси = {ShowDraft(entry.Size, " мм")}; α = {ShowDraft(entry.Turn, "°")}; β = {ShowDraft(entry.Roll, "°")}"
                : "Прямая: " + ShowDraft(entry.Size, " мм")));
        }
        if (UseEnds) inputs.AddRange(EndFields.Select(e => new ReportItem(e.Label, Property(e))));
        else inputs.Add(new("Торцевые припуски", "Не применяются"));

        List<ReportItem> steps =
        [
            new("Система координат", Construction), new("Длина", "Lоси = Σ Lпр + Σ (Rоси × |α|). Углы в формулах — радианы."),
            new("Направления", "Тройки: X; Y; Z. Координаты и радиусы в мм. T — касательная, N — нормаль плоскости гиба.")
        ];
        foreach (var line in Map)
        {
            var s = line.Segment;
            string center = s.Center is Point3 c ? $" Центр {TubeMapRow.Exact(c)} мм." : "";
            steps.Add(new($"{line.Number}. {s.Id} · {line.Kind}", line.Formula + "\n" +
                $"{TubeMapRow.Exact(s.Start)} → {TubeMapRow.Exact(s.End)} мм.{center}\n" +
                $"T: {TubeMapRow.Exact(s.StartTangent)} → {TubeMapRow.Exact(s.EndTangent)}; N: {TubeMapRow.Exact(s.PlaneNormal)}."));
        }
        steps.Add(new("Торцевые припуски", Equation));
        steps.Add(new("Длина и масса", BlankCalculator.Method.Formula));
        var sketch = Scene?.Illustration("Аксонометрия пространственной оси. Дуги показаны по точкам; длины рассчитаны аналитически.");
        List<ReportItem> warnings = [new("Назначение", Scope), new("Проверка просвета", Clearance + ". " + Margin)];
        warnings.AddRange(Notices.Select(x => new ReportItem(x.Code + " · " + x.Target, x.Reason + "\n" + x.Hint)));
        List<ReportItem> totals =
        [
            new("По оси", Value(Geometry?.TotalLengthMm)), new("Сумма припусков", Value(Stock?.AllowanceTotalMm)),
            new("Длина с припусками · оценка", Value(Stock?.BlankLengthMm)), new("Технологическая поправка", "Не учтена")
        ];
        List<ReportItem> mass = [new("Основание", MassOptions.Single(c => c.Key == MassKey).Name)];
        mass.AddRange(MaterialFields.Select(f => new ReportItem(f.Label, Property(f))));
        if (MassKey != "none")
            mass.Add(new("Применение", NeedConfirmation ? "Не подтверждено" : "Подтверждено пользователем для сечения"));
        mass.Add(new("Площадь сечения", Value(Stock?.SectionAreaMm2, "мм²")));
        mass.Add(new("Масса детали", Value(Stock?.ProductMassKg, "кг")));
        mass.Add(new("Масса с припусками", Value(Stock?.BlankMassKg, "кг")));
        if (Geometry?.TotalLengthMm is double length) totals.AppendView("Ось", output.Length(length));
        if (Stock?.BlankLengthMm is double blank) totals.AppendView("С припусками", output.Length(blank));
        if (Stock?.SectionAreaMm2 is double area) mass.AppendView("Площадь", output.Area(area));
        if (Stock?.ProductMassKg is double product) mass.AppendView("Масса детали", output.Mass(product));
        if (Stock?.BlankMassKg is double weight) mass.AppendView("Масса с припусками", output.Mass(weight));
        warnings.Add(output.Explanation());
        var report = new CalculationReport(identity, Status, DateTimeOffset.Now,
            typeof(Workspace).Assembly.GetName().Version?.ToString(3) ?? "Не определена", sketch, inputs,
            new("Пространственная ось · " + Method, TubeDraft.CurrentVersion,
                $"BendCalc §8.3: прямая и круговая дуга в локальной системе. {BlankCalculator.Method.Id} / {BlankCalculator.Method.Version}",
                Scope + " " + Margin), steps, totals, warnings) { Mass = mass };
        return new(report, "Пространственная гибка · расчётная карта", Remember, Scene: Scene);
    }

    private static readonly string[] MapColumns =
    [
        "Область применения", "Статус", "Обозначение", "Сечение", "№", "ID", "Участок",
        "Длина, мм", "Rоси, мм", "Поворот α, °", "Разворот плоскости β, °",
        "X0, мм", "Y0, мм", "Z0, мм", "X1, мм", "Y1, мм", "Z1, мм", "Xц, мм", "Yц, мм", "Zц, мм",
        "T0 X", "T0 Y", "T0 Z", "T1 X", "T1 Y", "T1 Z", "N X", "N Y", "N Z", "Метод и версия"
    ];
    private IEnumerable<IReadOnlyList<CsvValue>> ExportRows()
    {
        static CsvValue Number(double? v)
        {
            if (v is not double x) return CsvValue.Text("");
            // Preserve magnitudes that do not survive conversion to the exchange's decimal type.
            var d = (decimal)x;
            return (double)d == x ? CsvValue.Number(d) : CsvValue.Text(x.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
        static CsvValue Degrees(double? v) => Number(v is double q ? double.RadiansToDegrees(q) : null);
        static CsvValue[] Vector(Point3? p) => [Number(p?.X), Number(p?.Y), Number(p?.Z)];
        foreach (var row in Map)
        {
            var s = row.Segment;
            yield return
            [
                CsvValue.Text(Scope), CsvValue.Text(Status), CsvValue.Text(draft.Identity?.Designation ?? ""),
                CsvValue.Text(SectionNote), Number(row.Number), CsvValue.Text(row.Id), CsvValue.Text(row.Kind),
                Number(s.LengthMm), Number(s.CenterRadiusMm), Degrees(s.TurnRad), Degrees(s.PlaneRollRad),
                .. Vector(s.Start), .. Vector(s.End), .. Vector(s.Center), .. Vector(s.StartTangent), .. Vector(s.EndTangent),
                .. Vector(s.PlaneNormal), CsvValue.Text($"{Method} / {TubeDraft.CurrentVersion}")
            ];
        }
    }
    public void ExportMap(string path, bool book)
    {
        if (!Valid) throw new InvalidOperationException("Нет действительной карты гибки.");
        if (book) XlsxExchange.WriteNew(path, "Карта гибки", MapColumns, ExportRows());
        else CsvExport.WriteNew(path, MapColumns, ExportRows());
    }
}
