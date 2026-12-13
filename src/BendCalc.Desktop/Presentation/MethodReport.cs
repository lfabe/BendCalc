using BendCalc.Calculations;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Presentation;

public sealed partial class Workspace
{
    public ReportIdentity MethodIdentity => Tool.Identity ?? new("", ActiveMethod.Name, "", "", "");

    public void RememberMethodIdentity(ReportIdentity identity)
    {
        ValidateIdentity(identity);
        if (identity != MethodIdentity) SetTool(Tool with { Identity = identity }, false);
    }

    public CalculationReport CreateMethodReport(ReportIdentity identity, DateTimeOffset date)
    {
        ValidateIdentity(identity);
        var card = ActiveMethod;
        var source = Tool;
        var view = Evaluation;
        var sketch = WindingPresenter.Sketch(view);
        List<ReportItem> inputs = [];
        foreach (var f in MethodPresenter.Fields(card))
        {
            string text = source.Inputs[f.Key];
            if (text != "" && f.Options != null) text = f.Options.Single(c => c.Key == text).Name;
            inputs.Add(new(f.Label, string.IsNullOrWhiteSpace(text) ? "Не задано" : f.Unit is "" or "1" ? text : text + " " + f.Unit));
        }
        if (IsSpringback) inputs.Add(new("Интерполяция", source.Interpolate ? "Линейная между узлами" : "Только точные узлы"));
        if (IsCalibration) inputs.Add(new("Длина без припусков", source.WithoutAllowances ? "Подтверждено" : "Не подтверждено"));

        bool valid = view.Values.Count > 0;
        List<ReportItem> steps = [new("Формулы", card.Formula)];
        if (view.Substitution != "") steps.Add(new("Подстановка", view.Substitution));
        if (view.Winding is { } curve)
        {
            steps.Add(new("Начало оси кривой", WindingPresenter.Point(curve.Start) + " мм"));
            steps.Add(new("Конец оси кривой", WindingPresenter.Point(curve.End) + " мм"));
            if (view.WindingInput is HelixInput)
                steps.Add(new("Прямые и переходы", "Учтены длинами. Их координаты и пространственное положение не проверены."));
        }

        var issues = view.Diagnostics.Select(n => new ReportItem($"{n.Code} · {n.Target}", n.Reason + "\n" + n.Hint)).ToList();
        issues.Add(DisplayUnits.Explanation());
        issues.Add(new("Происхождение", view.Origin));
        issues.Add(new("Применимость", card.Verification));
        if (sketch?.ProjectionNote is string note) issues.Add(new("Чтение эскиза", note));
        else if (view.Scene != null) issues.Add(new("Эскиз", "Масштаб выходит за пределы безопасной печати. См. координаты и формулы."));
        else issues.Add(new("Эскиз", "Отдельная методика не использует текущую деталь или геометрию другого расчёта."));
        var origin = source.IsExample ? "Демонстрационные данные" : "Данные пользователя";
        var status = valid ? origin + " · " + view.Status : "Недействительный расчёт · " + origin;
        var results = view.Values.Select(o => new ReportItem(o.Label, o.Exact)).ToList();
        foreach (var value in view.Values) results.AppendView(value.Label, value.Reading(DisplayUnits));
        if (!valid) results.Add(new("Результат", "Отсутствует. См. диагностику."));
        return new(identity, status, date, typeof(Workspace).Assembly.GetName().Version?.ToString(3) ?? "Не определена",
            sketch, inputs, new($"{card.Name} · {card.Id}", card.Version, MethodSource, card.Applicability), steps,
            results, issues)
        {
            ResultsTitle = "Результаты расчёта",
            SketchUnavailableNote = WindingCalculation.All.Contains(card) ? null : "Для этой методики эскиз не предусмотрен.",
            Mass = [new("Масса", "В эту самостоятельную методику не входит.")]
        };
    }
}
