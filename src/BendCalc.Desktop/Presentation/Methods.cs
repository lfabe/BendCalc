using System.Collections.Immutable;
using System.Globalization;
using BendCalc.Calculations;
using BendCalc.Infrastructure.Export;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

internal sealed record MethodDraft(string Version, ImmutableDictionary<string, string> Inputs, bool IsExample,
    bool Interpolate, bool WithoutAllowances, ReportIdentity? Identity = null);
internal sealed record MethodInput(string Key, string Label, string Unit, string Example, bool IsNumber = true,
    int Limit = 64, bool Optional = false, IReadOnlyList<Choice>? Options = null);
public sealed record Output(string Label, double Number, string Unit = "мм")
{
    private string Suffix => Unit is "" or "1" ? "" : " " + Unit;
    public decimal? DecimalValue { get; init; }
    internal OutputFormat UnitFormat { get; init; } = OutputFormat.Default;
    internal double? OriginalRadians { get; init; }
    internal OutputReading Reading(OutputFormat f) => OriginalRadians is double q ? f.Angle(q) : f.Read(Number, Unit);
    public string Value => Reading(UnitFormat).ForScreen();
    public string Exact => DecimalValue is decimal fixedValue
        ? fixedValue.ToString("0.############################", Russian) + Suffix : Raw(Number) + Suffix;
}

public sealed record MethodView(IReadOnlyList<Output> Values, IReadOnlyList<Notice> Diagnostics,
    bool IsExample, string Detail)
{
    internal MethodView WithFormat(OutputFormat f) => this with
    {
        Values = Values.Select(value => value with { UnitFormat = f }).ToArray()
    };
    public WindingResult? Winding { get; init; }
    internal WindingInput? WindingInput { get; init; }
    public CurveScene? Scene { get; init; }
    public bool HasScene => Scene != null;
    public string PointText { get; init; } = "";
    public string Substitution { get; init; } = "";
    public bool HasSubstitution => Substitution.Length > 0;
    public string? ResolvedSource { get; init; }
    public string Status => Values.Count == 0 ? "Нет действительного результата" : Detail;
    public string Origin => IsExample
        ? "Демонстрационные данные. Изменения примера не подтверждают методику."
        : "Собственные данные. Не аттестация процесса и не выбор инструмента.";
}

public sealed partial class Workspace
{
    internal static readonly ImmutableArray<MethodCard> Cards = [.. CalculationMethods.All, .. WindingCalculation.All, .. TechnologyPresenter.All];
    public IReadOnlyList<MethodCard> Methods => Cards;
    public MethodCard ActiveMethod
    {
        get => Methods.Single(x => x.Id == state.SelectedTool);
        set
        {
            if (value is null || value.Id == state.SelectedTool || !Methods.Contains(value)) return;
            Commit(state with { SelectedTool = value.Id }, true, true);
        }
    }
    private MethodDraft Tool => state.Tools.TryGetValue(state.SelectedTool, out var record)
        ? record : MethodPresenter.New(ActiveMethod, false);
    public IReadOnlyList<Field> MethodFields { get; private set; } = [];
    public MethodView Evaluation { get; private set; } = null!;
    public string MethodSource => Evaluation.ResolvedSource ?? ActiveMethod.Source;
    public bool IsSpringback => ActiveMethod == CalculationMethods.Springback;
    public bool IsCalibration => ActiveMethod == CalculationMethods.SheetInverse;
    public bool IsProfile => IsSpringback || MethodPresenter.IsSheetRule(ActiveMethod);
    public bool Interpolate
    {
        get => Tool.Interpolate;
        set { if (IsSpringback && Tool.Interpolate != value) SetTool(Tool with { Interpolate = value }, true); }
    }
    public bool WithoutAllowances
    {
        get => Tool.WithoutAllowances;
        set { if (IsCalibration && Tool.WithoutAllowances != value) SetTool(Tool with { WithoutAllowances = value }, true); }
    }
    public void LoadExample() => SetTool(MethodPresenter.New(ActiveMethod, true), true);
    public void ClearMethod() => SetTool(MethodPresenter.New(ActiveMethod, false), true);
    private void SetTool(MethodDraft value, bool rebuild) =>
        Commit(state with { Tools = state.Tools.SetItem(state.SelectedTool, value) }, rebuild, true);

    private object methodSession = new();
    private void BuildMethodEditors()
    {
        var method = ActiveMethod;
        var session = methodSession = new object();
        var inputs = Tool.Inputs;
        MethodFields = MethodPresenter.Fields(method).Select(spec =>
            new Field(spec.Key, spec.Label, spec.Unit, () => inputs[spec.Key], v =>
            {
                if (!ReferenceEquals(session, methodSession) || method != ActiveMethod ||
                    spec.Options != null && !spec.Options.Any(c => c.Key == v)) return;
                var current = Tool;
                inputs = current.Inputs.SetItem(spec.Key, v);
                bool reset = method == TechnologyPresenter.Published && spec.Key == "grade";
                if (reset) inputs = inputs.SetItem("delivery", "");
                SetTool(current with { Inputs = inputs }, false);
                if (reset) MethodFields.Single(f => f.Key == "delivery").Refresh();
            }, limit: spec.Limit, multiline: spec.Key == "pairs", options: spec.Options)).ToArray();
    }
    private void EvaluateTool() => Evaluation = MethodPresenter.Run(ActiveMethod, Tool).WithFormat(DisplayUnits);
}

internal static class MethodPresenter
{
    internal static bool IsSheetRule(MethodCard m) => m == CalculationMethods.SheetK ||
        m == CalculationMethods.SheetBA || m == CalculationMethods.SheetBD;

    public static MethodDraft New(MethodCard m, bool example) => new(m.Version,
        Fields(m).ToImmutableDictionary(x => x.Key, x => example ? x.Example : ""), example,
        example && m == CalculationMethods.Springback, example && m == CalculationMethods.SheetInverse);

    public static IReadOnlyList<MethodInput> Fields(MethodCard m)
    {
        if (TechnologyPresenter.All.Contains(m)) return TechnologyPresenter.Fields(m);
        if (WindingCalculation.All.Contains(m)) return WindingPresenter.Fields(m);
        List<MethodInput> fields = [];
        if (IsSheetRule(m) || m == CalculationMethods.SheetInverse)
        {
            fields.AddRange([
                new("a", "A · Наружная полка до вершины", "мм", "40"),
                new("b", "B · Наружная полка до вершины", "мм", "60"),
                new("t", "t · Толщина листа", "мм", "2"),
                new("r", "Ri · Внутренний радиус", "мм", "2"),
                new("turn", "θ · Поворот со знаком", "°", "90")
            ]);
            if (m == CalculationMethods.SheetInverse)
            {
                fields.Add(new("measured", "L · Измеренная длина", "мм", "96"));
                fields.Add(new("error", "δL · Погрешность длины (если известна)", "мм", "0,1", Optional: true));
            }
            else fields.Add(m == CalculationMethods.SheetK ? new("k", "K · Доля толщины", "1", "0,4")
                : m == CalculationMethods.SheetBA ? new("ba", "BA · Длина зоны гиба", "мм", "4,39822971502571")
                : new("bd", "BD · Вычет", "мм", "3,60177028497429"));
        }
        else if (m == CalculationMethods.TubeGeometry)
            fields.AddRange([new("d", "D · Наружный диаметр", "мм", "38,1"), new("t", "t · Стенка", "мм", "1,65"),
                new("r", "R · Осевой радиус", "мм", "76,2")]);
        else if (m == CalculationMethods.Ovality)
            fields.AddRange([new("d", "D · Номинальный наружный диаметр", "мм", "38,1"),
                new("max", "Dmax · Максимальный диаметр", "мм", "38,7"),
                new("min", "Dmin · Минимальный диаметр", "мм", "37,6"),
                new("station", "Общее сечение обоих замеров", "", "Q1", false)]);
        else if (m == CalculationMethods.Springback)
            fields.AddRange([new("target", "Свободный поворот со знаком", "°", "75"),
                new("r", "Внутренний радиус", "мм", "2"),
                new("pairs", "Замеры: свободный; нагруженный (одна пара на строку)", "°",
                    "35; 36\n60; 62,2\n90; 93,4", false, 16000)]);
        else throw new ArgumentException("Для этой методики нет формы ввода.");

        if (IsSheetRule(m) || m == CalculationMethods.Springback)
            fields.AddRange([
                new("material", "Материал", "", "Условный образец", false, 120),
                new("state", "Состояние", "", "Учебное", false, 120),
                new("section", "Сечение и размеры", "", "Лист 2 мм", false, 120),
                new("orientation", "Ориентация", "", "Поперёк прокатки", false, 120),
                new("machine", "Станок", "", "Учебная установка", false, 120),
                new("tool", "Инструмент", "", "Учебная пара", false, 120),
                new("process", "Технология", "", "Один гиб", false, 120),
                new("record", "Идентификатор записи", "", "DEMO-01", false),
                new("version", "Версия записи", "", "1", false),
                new("source", "Источник данных", "", "Контрольный пример ADR-0001", false, 500),
                new("author", "Автор записи", "", "BendCalc", false, 120),
                new("date", "Дата · дд.мм.гггг", "", "13.12.2026", false, 10)
            ]);
        return fields;
    }

    public static MethodView Run(MethodCard m, MethodDraft draft)
    {
        if (TechnologyPresenter.All.Contains(m)) return TechnologyPresenter.Evaluate(m, draft);
        var values = draft.Inputs;
        var numbers = new Dictionary<string, double>();
        MethodView Fail(string code, string field, string reason, string hint) =>
            new([], [new(code, field, reason, hint)], draft.IsExample, "");
        foreach (var item in Fields(m))
        {
            var text = values[item.Key];
            if (string.IsNullOrWhiteSpace(text))
            {
                if (item.Optional) continue;
                return Fail("BC-001", item.Label, "Нет значения.", "Заполните поле или откройте маркированный пример.");
            }
            if (!item.IsNumber) continue;
            if (Parse(text) is not double x)
                return Fail(item.Unit == "°" || item.Key == "r" ? "BC-003" : "BC-002",
                    item.Label, "Неверное число.", "Проверьте знак и десятичный разделитель.");
            numbers.Add(item.Key, x);
        }
        if (WindingCalculation.All.Contains(m)) return WindingPresenter.Evaluate(m, numbers, draft.IsExample);
        double N(string k) => numbers[k];
        MethodView Result<T>(CalculationOutcome<T> result, Func<T, IReadOnlyList<Output>> outputs,
            Func<T, string> description, Func<T, string>? substitute = null) where T : class
        {
            var notices = result.Diagnostics.Select(x => new Notice(x.Code, x.Parameter,
                x.Reason + (x.ObservedValue is double observation
                    ? $" Наблюдение: {Display(observation, 8)} {x.Unit} (не для применения)." : ""), x.Correction)).ToArray();
            return result.Value is { } value
                ? new(outputs(value), notices, draft.IsExample, description(value)) { Substitution = substitute?.Invoke(value) ?? "" }
                : new([], notices, draft.IsExample, "");
        }

        if (m == CalculationMethods.TubeGeometry)
            return Result(RoundTube.Estimate(new(N("d"), N("t"), N("r"))), x =>
                [new("Rоси / Dнар", x.RadiusToDiameter, "1"), new("Dнар / t", x.DiameterToThickness, "1"),
                 new("Удлинение образующей", x.OuterElongationPercent, "%"),
                 new("Наружная стенка", x.EstimatedOuterWallMm),
                 new("Утонение", x.EstimatedThinningPercent, "%")], _ => "Геометрическая оценка, не замер",
                    x => $"R/D = {values["r"]}/{values["d"]}; D/t = {values["d"]}/{values["t"]}. " +
                        $"u = {values["d"]}/(2 × {values["r"]}); tнар = {values["t"]}/(1 + u) = {Raw(x.EstimatedOuterWallMm)} мм.");

        if (m == CalculationMethods.Ovality)
            return Result(RoundTube.MeasureOvality(new(N("d"), new(values["station"], N("max")),
                new(values["station"], N("min")))), x => [new("Овальность", x.Percent, "%")],
                _ => "По фактическим замерам одного сечения",
                x => $"O = 100 × ({values["max"]} − {values["min"]})/{values["d"]} = {Raw(x.Percent)} %.");

        SheetGeometry Sheet() => new(N("a"), N("b"), N("t"), N("r"), double.DegreesToRadians(N("turn")),
            FlangeReference.OutsideVirtualApex);
        if (m == CalculationMethods.SheetInverse)
            return Result(SheetBend.Calibrate(new(Sheet(), N("measured"), draft.WithoutAllowances,
                numbers.TryGetValue("error", out var error) ? error : null)), x =>
            {
                List<Output> results = [new("K эффективный", x.EffectiveK, "1"), new("OSSB · Отступ", x.SetbackMm),
                    new("BA", x.BendAllowanceMm), new("BD", x.BendDeductionMm),
                    new("Чувствительность K к длине", x.KSensitivityPerMm, "1/мм")];
                if (x.KUncertainty is double e) results.Add(new("Погрешность K от длины", e, "1"));
                return results;
            }, _ => "Один образец, не утверждённый профиль");

        if (!DateOnly.TryParseExact(values["date"], "dd.MM.yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)) return Fail("BC-012", "Дата", "Дата не распознана.", "Формат: дд.мм.гггг.");
        var profile = new ProfileReference(values["record"], values["version"], values["source"], values["author"],
            date, draft.IsExample ? ProfileStatus.Demonstration : ProfileStatus.User);
        var conditions = new BendConditions(values["material"], values["state"], values["section"],
            values["orientation"], values["machine"], values["tool"], values["process"]);
        if (IsSheetRule(m))
        {
            var geometry = Sheet();
            var rule = new SheetRule(profile, conditions, geometry.ThicknessMm, geometry.InsideRadiusMm, geometry.TurnRad,
                numbers.TryGetValue("k", out var k) ? k : null, numbers.TryGetValue("ba", out var ba) ? ba : null,
                numbers.TryGetValue("bd", out var bd) ? bd : null);
            return Result(SheetBend.Calculate(new(geometry, conditions, rule)), x =>
                [new("Длина развёртки", x.FlatLengthMm), new("OSSB · Отступ", x.SetbackMm),
                 new("Прямая A", x.StraightAMm), new("Прямая B", x.StraightBMm),
                 new("BA · Зона гиба", x.BendAllowanceMm), new("BD · Вычет", x.BendDeductionMm)],
                _ => "Один гиб, без припусков. По заданному профилю");
        }

        var samples = ImmutableArray.CreateBuilder<SpringbackPoint>();
        int index = 0;
        foreach (var line in values["pairs"].ReplaceLineEndings("\n").Split('\n'))
        {
            index++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var pair = line.Split(';');
            if (pair.Length != 2 || Parse(pair[0]) is not double released || Parse(pair[1]) is not double loaded)
                return Fail("BC-003", $"Замер {index}", "Требуется пара углов.", "Введите через точку с запятой: 60; 62,2");
            samples.Add(new(double.DegreesToRadians(released), double.DegreesToRadians(loaded)));
        }
        var scope = new SpringbackScope(conditions, N("r"), AngleConvention.TurnRadians, SpringbackRadiusBasis.Inside);
        var ruleSet = new SpringbackProfile(profile, scope, samples.ToImmutable(),
            draft.Interpolate ? InterpolationRule.PiecewiseLinear : InterpolationRule.ExactOnly);
        return Result(Springback.Evaluate(new(double.DegreesToRadians(N("target")), scope,
                profile.Id, profile.Version, ruleSet)), x =>
            [new("Нагруженный поворот", double.RadiansToDegrees(x.LoadedRad), "°") { OriginalRadians = x.LoadedRad },
             new("Компенсация со знаком", double.RadiansToDegrees(x.CompensationRad), "°") { OriginalRadians = x.CompensationRad },
             new("Свободный поворот", double.RadiansToDegrees(x.ReleasedRad), "°") { OriginalRadians = x.ReleasedRad }],
            x => x.IsInterpolated ? $"Интерполяция между {Display(double.RadiansToDegrees(x.Lower.ReleasedRad))}° и " +
                $"{Display(double.RadiansToDegrees(x.Upper.ReleasedRad))}°" : "Точный узел таблицы",
            x =>
            {
                static string Deg(double q) => Raw(double.RadiansToDegrees(q)) + "°";
                string calculation = x.IsInterpolated
                    ? $"p = {Deg(x.Lower.LoadedRad)} + ({Deg(x.Upper.LoadedRad)} − {Deg(x.Lower.LoadedRad)}) × " +
                        $"({values["target"]}° − {Deg(x.Lower.ReleasedRad)}) / ({Deg(x.Upper.ReleasedRad)} − {Deg(x.Lower.ReleasedRad)})"
                    : $"p = {Deg(x.LoadedRad)}";
                return calculation + $". Δ = {Deg(x.LoadedRad)} − ({values["target"]}°) = {Deg(x.CompensationRad)}. " +
                    "Ввод и вывод в градусах, вычисление в радианах. Δ добавляют к свободному повороту.";
            });
    }
}
