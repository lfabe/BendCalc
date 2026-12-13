using BendCalc.Calculations;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Export;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public sealed partial class Workspace
{
    internal static void ValidateIdentity(ReportIdentity input)
    {
        string?[] values = [input.Designation, input.PartName, input.Variant, input.Author, input.Reviewer];
        if (values.Any(x => x == null || x.Length > 512 || x.Any(c => char.IsControl(c) && c is not ('\t' or '\n' or '\r'))))
            throw new FormatException("Проверьте реквизиты расчётного листа. Каждая строка — не более 512 знаков.");
    }

    public ReportIdentity ReportIdentityFor(bool selectedRow)
    {
        var identity = state.Identity ?? new ReportIdentity("", "", "", "", "");
        return !selectedRow ? identity : RowIdentity(identity, CurrentReportRow());
    }
    private BatchRow CurrentReportRow() => Batch.Selected ?? throw new InvalidOperationException("Выберите исполнение.");
    private static ReportIdentity RowIdentity(ReportIdentity identity, BatchRow row) =>
        identity with { Designation = row.Designation, PartName = row.Name, Variant = row.Number };

    public void RememberIdentity(ReportIdentity input, bool selectedRow)
    {
        ValidateIdentity(input);
        var original = ReportIdentityFor(false);
        var updated = selectedRow ? original with { Author = input.Author, Reviewer = input.Reviewer } : input;
        if (original == updated) return;
        Record(state with { Identity = updated });
        HeaderChanged();
    }

    /// <summary>Construct one immutable snapshot. A row never falls back to the open single-part result.</summary>
    public CalculationReport CreateReport(bool selectedRow, ReportIdentity identity, DateTimeOffset date)
    {
        ValidateIdentity(identity);
        if (!selectedRow)
        {
            var report = ReportBuilder.Create(identity, date, Part, state.Blank ?? BlankDraft.Empty,
                Drawing, Blank.Result, Blank.Notices);
            return Part.Source == null ? report : report with
            {
                Diagnostics = [.. report.Diagnostics, new ReportItem("Сверка DXF", DxfStatus)]
            };
        }
        var row = CurrentReportRow();
        var pattern = Batch.Pattern;
        return ReportBuilder.Create(RowIdentity(identity, row), date, pattern.Shape, pattern.Blank,
            row.Drawing, row.Blank, row.Notices, pattern, row);
    }
}

internal static class ReportBuilder
{
    private static string Entered(string? text) => string.IsNullOrWhiteSpace(text) ? "Не задано" : text;
    private static string Quantity(double? value, string unit = "мм") =>
        value is double n && double.IsFinite(n) ? Raw(n) + " " + unit : "Нет результата";
    private static string Flag(bool on) => on ? "да" : "нет";
    private static string Point(Point2 p) => $"({Raw(p.X)}; {Raw(p.Y)})";

    internal static CalculationReport Create(ReportIdentity identity, DateTimeOffset date, PartDraft shape, BlankDraft draft,
        Drawing drawing, BlankResult? blank, IReadOnlyList<Notice> notices, BatchPattern? batch = null, BatchRow? row = null)
    {
        var model = drawing.Model;
        bool partial = model?.IsPartial == true || blank?.Status == CalculationStatus.Partial;
        bool complete = model != null && !partial && blank is
            { Status: CalculationStatus.Geometric or CalculationStatus.Profiled, BlankLengthMm: > 0 };
        var status = partial ? "Частичный расчёт · не является полной заготовкой"
            : !complete ? "Недействительный расчёт заготовки · только диагностика"
            : blank!.Status == CalculationStatus.Profiled ? "По поправке пользователя · в указанных условиях"
            : "Геометрическая оценка · без технологической поправки";
        var method = BlankCalculator.Method;
        var inputs = Parameters(shape, draft, batch, row);
        var steps = Breakdown(model, method);
        var results = Totals(model, draft, blank, complete);
        var mass = Mass(draft, blank, complete);
        var messages = drawing.Diagnostics.Concat(notices).Distinct()
            .Select(x => new ReportItem($"{x.Code} · {x.Target}", $"{x.Reason}\n{x.Hint}")).ToList();
        var units = drawing.Units;
        if (model != null)
        {
            results.AppendView("Ось", units.Length(model.Length));
            if (model.IsPartial) results.AppendView("Участки", units.Length(model.IncludedLength));
        }
        if (complete && blank?.BlankLengthMm is double length)
            results.AppendView("Заготовка", units.Length(length));
        if (blank?.SectionAreaMm2 is double area) mass.AppendView("Площадь", units.Area(area));
        if (blank?.ProductMassKg is double product) mass.AppendView("Масса детали", units.Mass(product));
        if (complete && blank?.BlankMassKg is double weight) mass.AppendView("Масса заготовки", units.Mass(weight));
        messages.Add(units.Explanation());
        messages.Add(new("Область применения", method.Verification));
        if (model != null)
            messages.Add(new("Чтение эскиза",
                "Ось — штрихпунктир, поверхности — сплошные. X и Y — габариты материала по осям проекта, а не исходная размерная база. Значения подписей округлены для чтения; для расчёта используются исходные данные."));
        messages.Add(new("Оформление", "Проверочный расчётный лист. Соответствие ЕСКД не заявлено."));
        var appVersion = typeof(Workspace).Assembly.GetName().Version?.ToString(3) ?? "Версия не определена";
        return new(identity, status, date, appVersion, model == null ? null : ReportDrawing.Create(model),
            inputs, new($"{method.Name} · {method.Id}", method.Version, method.Source, method.Applicability),
            steps, results, messages) { Mass = mass };
    }

    private static List<ReportItem> Parameters(PartDraft s, BlankDraft blank, BatchPattern? batch, BatchRow? row)
    {
        var template = TemplateCatalog.All.FirstOrDefault(t => t.Id == s.Id);
        List<ReportItem> items =
        [
            new("Форма", $"{template?.Name ?? "Конструктор цепочки"} · {s.Id ?? "CHAIN"} / {s.Version}"),
            new("Начало до преобразований", $"X = {Entered(s.Placement["x"])} мм; Y = {Entered(s.Placement["y"])} мм"),
            new("Начальное направление / поворот", Entered(s.Placement["heading"]) + "°"),
            new("Преобразования", $"Отразить: {Flag(s.Mirror)}; обратить обход: {Flag(s.Reverse)}; замкнуть: {Flag(s.Closed)}"),
            new("Сечение", s.Section switch
            {
                SectionKind.Hexagon => "Правильное шестигранное, размер под ключ",
                SectionKind.Rectangle => "Прямоугольное",
                _ => blank.Tube ? "Круглая труба; d — наружный диаметр" : "Круглое сплошное"
            })
        ];
        if (s.Source != null) items.AddRange(s.Source.Report());
        if (template != null)
        {
            var layout = template.Layouts.Single(l => l.Basis == s.Basis && l.Variant == s.Variant);
            var basis = new LayoutChoice(layout);
            items.Add(new("Размерная база", $"{basis.Name} ({s.Basis}) · {basis.Hint}"));
            if (row == null)
                foreach (var f in layout.Fields)
                {
                    string key = f.Keys.Single(s.Parameters.ContainsKey);
                    items.Add(new(Labels.Name(key), Entered(s.Parameters[key]) + (f.Unit == "deg" ? "°" : " мм")));
                }
        }
        else
        {
            items.Add(new("Размерная база", "Прямые по касаниям, для каждой дуги указан свой радиус и знаковый поворот."));
            int number = 0;
            foreach (var link in s.Links)
            {
                string basis = link.Basis switch { RadiusBasis.Inner => "внутр.", RadiusBasis.Outer => "наруж.", _ => "оси" };
                string description = link.Sweep == null ? $"L = {Entered(link.Size)} мм" :
                    $"R {basis} = {Entered(link.Size)} мм, θ = {Entered(link.Sweep)}°";
                items.Add(new($"{++number}. {link.Id} {link.Label}", description + "; учитывать: " + Flag(link.Included)));
            }
        }
        if (row != null && batch != null)
        {
            items.Add(new("Строка ведомости", $"{row.Position + 1}; количество: {Entered(row.Quantity)} шт."));
            items.Add(new("Примечание", Entered(row.Note)));
            foreach (var c in batch.Columns())
            {
                var own = row.Raw(c.Key);
                var detail = own.Length == 0 ? "из общего значения" : $"переопределение: {own}";
                string value = row.Resolved.TryGetValue(c.Key, out var resolved) ? Quantity(resolved, c.Unit) : "Нет результата";
                items.Add(new(c.Label, $"Общее: {Entered(batch.Common[c.Key])}; {detail} → {value}"));
            }
        }
        else
        {
            var label = s.Section switch { SectionKind.Rectangle => "Ширина b", SectionKind.Hexagon => "Под ключ s", _ => "Диаметр d" };
            items.Add(new(label, Entered(s.Placement["size"]) + " мм"));
            if (s.Section == SectionKind.Rectangle) items.Add(new("Высота c", Entered(s.Placement["height"]) + " мм"));
            if (s.Section != SectionKind.Round) items.Add(new("Ориентация γ", Entered(s.Placement["orientation"]) + "°"));
            if (blank.Tube) items.Add(new("Толщина стенки", Entered(blank.Wall) + " мм"));
        }
        for (int i = 0; i < blank.Rows.Length; i++)
        {
            var allowance = blank.Rows[i];
            string number = row == null ? Entered(allowance.Length) + " мм" : "a" + (i + 1);
            items.Add(new($"Припуск {i + 1} · {Entered(allowance.Id)}",
                $"{number} · {Entered(allowance.Purpose)} · {Entered(allowance.Basis)} · {Entered(allowance.Operation)}"));
        }
        if (blank.UseCorrection)
        {
            var c = blank.Correction;
            items.Add(new("Источник поправки", $"{c["code"]} / {c["version"]} · {c["source"]}\n{c["author"]} · {c["date"]} · пользовательская запись"));
            items.Add(new("Ввод поправки", $"{Entered(c["delta"])} мм · {c["basis"]} · {c["operation"]}"));
        }
        return items;
    }

    private static List<ReportItem> Breakdown(GeometryModel? model, MethodCard method)
    {
        List<ReportItem> items =
        [
            new("Ось", "L = Σ Lпр + Σ (Rоси × |θ|), где θ — знаковый поворот в радианах."),
            new("Заготовка и масса", method.Formula)
        ];
        if (model == null) return items;
        foreach (var segment in model.Segments)
        {
            string coordinates = $"{Point(segment.Start)} → {Point(segment.End)} мм";
            string formula = segment.IsArc
                ? $"Rоси = {Quantity(segment.Radius)}; θ = {Quantity(segment.SweepRadians, "рад")}; центр {Point(segment.Center!.Value)} мм.\n" +
                  $"{Quantity(segment.Radius)} × |{Quantity(segment.SweepRadians, "рад")}| = {Quantity(segment.Length)}"
                : "Lпр = " + Quantity(segment.Length);
            var included = segment.Included ? "" : " · исключён из выбранной суммы";
            items.Add(new($"{segment.Id} · {(segment.IsArc ? "дуга" : "прямая")} {segment.Label}", $"{coordinates}\n{formula}{included}"));
        }
        items.Add(new(model.IsPartial ? "Сумма по имеющейся цепочке" : "Сумма по полной оси", $"{Quantity(model.StraightLength)} + {Quantity(model.ArcLength)} = {Quantity(model.Length)}"));
        return items;
    }

    private static List<ReportItem> Totals(GeometryModel? model, BlankDraft draft, BlankResult? blank, bool complete)
    {
        var items = new List<ReportItem> { new(model?.IsPartial == true ? "Длина имеющейся цепочки" : "Полная геометрическая длина", Quantity(model?.Length)) };
        if (model?.IsPartial == true) items.Add(new("Только включённые звенья", Quantity(model.IncludedLength)));
        foreach (var row in draft.Rows)
        {
            var resolved = blank?.Allowances.FirstOrDefault(x => x.Id == row.Id);
            items.Add(new("Припуск · " + Entered(row.Id),
                $"{row.Purpose} · {row.Basis} · {row.Operation} · {Quantity(resolved?.LengthMm)}"));
        }
        items.Add(new("Сумма припусков", Quantity(blank?.AllowanceTotalMm)));
        var correction = !draft.UseCorrection ? "Не учтена" : Quantity(blank?.TechnicalCorrectionMm);
        items.Add(new("Технологическая поправка", correction));
        if (complete)
        {
            var addition = draft.UseCorrection ? " + (" + correction + ")" : "";
            items.Add(new("Подстановка", $"{Quantity(model!.Length)}{addition} + ({Quantity(blank!.AllowanceTotalMm)})"));
        }
        items.Add(new("Заготовка", Quantity(complete ? blank!.BlankLengthMm : null)));
        return items;
    }

    private static List<ReportItem> Mass(BlankDraft draft, BlankResult? blank, bool complete)
    {
        var items = new List<ReportItem> { new("Площадь сечения", Quantity(blank?.SectionAreaMm2, "мм²")) };
        if (blank?.Density is { } d)
        {
            items.Add(new("Материал и состояние", $"{d.Id} · {d.Designation} · {d.State}"));
            items.Add(new("Плотность", Quantity(d.DensityKgPerM3, d.Unit)));
            items.Add(new("Источник плотности", d.Source));
            items.Add(new("Версия и статус", $"{d.Version} · {(d.Kind == MaterialDataKind.Published ? "опубликовано" : "ввод пользователя")}"));
            items.Add(new("Примечание", d.Comment));
        }
        else if (blank?.LinearWeight is { } w)
        {
            items.Add(new("Материал и состояние", $"{w.Id} · {w.Designation} · {w.State}"));
            items.Add(new("Погонная масса", Quantity(w.LinearWeightKgPerM, w.Unit)));
            items.Add(new("Источник погонной массы", w.Source));
            items.Add(new("Версия и статус", $"{w.Version} · ввод пользователя"));
            items.Add(new("Примечание", w.Comment));
        }
        else
        {
            items.Add(new("Массовые свойства", draft.Material == "none" ? "Не заданы" : "Не применены: проверьте диагностику"));
        }
        items.Add(new("Масса детали", Quantity(blank?.ProductMassKg, "кг")));
        items.Add(new("Масса заготовки", Quantity(complete ? blank!.BlankMassKg : null, "кг")));
        return items;
    }
}
