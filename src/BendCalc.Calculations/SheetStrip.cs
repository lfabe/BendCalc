using System.Collections.Immutable;
using BendCalc.Geometry;
using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

/// <summary>Open, uniform sheet, parallel bend axes; the trace lies in the cross-section plane.</summary>
public static partial class SheetStrip
{
    public const int MaximumFolds = (GeometryBuilder.MaxElements - 1) / 2;
    public const int MaximumTableRows = 100_000;

    public static MethodCard Method { get; } = new(
        "sheet.strip.parallel", "1.0.0", "Развёртка полосы с параллельными гибами",
        "t, Ri, полки между касаниями или в проекции до наружных вершин, ширина (мм); повороты θ (рад); " +
        "профили K, BA, BD или таблица на каждый гиб; плотность ρ (кг/м³).",
        "Прямые, отступы, зоны и длина L (мм); площадь развёртки S (мм²); масса m (кг).",
        "OSSB=(Ri+t)·tan(|θ|/2); для проекции l=A−OSSBнач−OSSBкон, на торце отступ 0; " +
        "BA=|θ|·(Ri+K·t) либо явная BA, либо 2·OSSB−BD; L=Σl+ΣBA; S=L·b; m=ρ·S·t·10⁻⁹.",
        $"Открытая полоса без вырезов; от 1 до {MaximumFolds} гибов; 0<|θ|<π; положительные t, Ri и BA. " +
        "Нулевая прямая только при явном указании. Радиус средней линии для контроля контура Ri+t/2.",
        CalculationMethods.SheetK.Source + "; BendCalc, TECHNOLOGY.md, F-09.",
        "Аналитическая модель и численные контроли. Не подтверждает пригодность станка и профиля.",
        "Проекции 40/60/50, t=Ri=2; +90° K=0,4; −90° BA=5. Прямые 36/52/46; L=139+1,4π мм.");

    public static MethodCard TableMethod { get; } = new(
        "sheet.strip.measured-table", "1.0.0", "Таблица гибки для одной установки",
        "Знаковые повороты θ (рад); единая величина y: K (1), BA или BD (мм); версия и область таблицы.",
        "Значение y в узле или по соседним узлам; исходная запись и границы интервала.",
        "В узле y=yi. Только по разрешению профиля: y=y1+(y2−y1)·(θ−θ1)/(θ2−θ1).",
        $"До {MaximumTableRows} строк суммарно. Одна толщина, радиус, направление и условия на таблицу. " +
        "Нет экстраполяции, автоматического согласования повторов и переноса между установками.",
        "Autodesk Inventor 2022: Bend Tables, " +
        "https://help.autodesk.com/cloudhelp/2022/ENU/Inventor-Help/files/GUID-27FD9757-5B40-4528-B361-D9BDFDB2EA4D.htm ; " +
        "линейная интерполяция — явное правило BendCalc, не алгоритм изготовителя.",
        "Проверка области и численных примеров не повышает статус данных.",
        "Демонстрационная BA: 60° → 3 мм, 90° → 5 мм. При линейном правиле 75° → 4 мм.");

    private sealed record Resolved(SheetFlat Flat, MethodCard Method, SheetTableEvidence? Evidence,
        SheetPrecision.Setback Setback);

    public static CalculationOutcome<SheetStripResult> Calculate(SheetStripInput? input)
    {
        static CalculationOutcome<SheetStripResult> Reject(CalculationDiagnostic error) =>
            CalculationOutcome<SheetStripResult>.Invalid(Method, error);

        if (input is null) return Reject(Missing(nameof(SheetStripInput)));
        if (input.Folds.IsDefaultOrEmpty) return Reject(Missing(nameof(input.Folds)));
        if (input.Legs.IsDefaultOrEmpty) return Reject(Missing(nameof(input.Legs)));
        var n = input.Folds.Length;
        if (n > MaximumFolds || input.Legs.Length != n + 1)
            return Reject(Basis(nameof(input.Legs), $"Нужны от 1 до {MaximumFolds} гибов и на одну полку больше."));
        if (!Positive(input.ThicknessMm)) return Reject(Length(nameof(input.ThicknessMm)));
        if (input.WidthMm is double width && !Positive(width)) return Reject(Length(nameof(input.WidthMm)));
        if (CheckConditions(input.Conditions, input.Conditions) is { } invalidStock) return Reject(invalidStock);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var data = new Resolved[n];
        var profiles = new SheetTableResolver();
        var remainingRows = MaximumTableRows;
        for (var i = 0; i < n; i++)
        {
            var fold = input.Folds[i];
            if (fold is null || string.IsNullOrWhiteSpace(fold.Id)) return Reject(Missing($"Folds[{i}].Id"));
            if (!ids.Add(fold.Id)) return Reject(Duplicate(fold.Id));
            if (fold.Table?.Profile is { Points.IsDefaultOrEmpty: false } table)
            {
                remainingRows -= table.Points.Length;
                if (remainingRows < 0)
                    return Reject(Scope($"{fold.Id}.Table", "Превышен лимит объёма измерений.",
                        $"Выберите не более {MaximumTableRows} строк по всем гибам."));
            }
            if (Resolve(input, fold, profiles, out var result) is { } error)
                return Reject(error with { Parameter = $"{fold.Id}.{error.Parameter}" });
            data[i] = result!;
        }

        var legs = ImmutableArray.CreateBuilder<SheetStraight>(n + 1);
        var elements = new List<ChainElement>(2 * n + 1);
        var arcIndices = new int[n];
        var station = 0d;
        for (var i = 0; i <= n; i++)
        {
            var leg = input.Legs[i];
            if (leg is null || string.IsNullOrWhiteSpace(leg.Id)) return Reject(Missing($"Legs[{i}].Id"));
            if (!ids.Add(leg.Id)) return Reject(Duplicate(leg.Id));
            var inward = i > 0 ? data[i - 1].Setback : default;
            var outward = i < n ? data[i].Setback : default;
            if (Straighten(leg, station, inward, outward, out var straight) is { } problem) return Reject(problem);
            legs.Add(straight!);
            if (straight!.StraightMm > 0) elements.Add(new Straight(leg.Id, straight.StraightMm));
            station = straight.EndMm;
            if (i == n) break;
            var fold = input.Folds[i];
            arcIndices[i] = elements.Count;
            elements.Add(new Arc(fold.Id, fold.InsideRadiusMm, fold.TurnRad, RadiusBasis.Inner));
            var allowance = data[i].Flat.BendAllowanceMm;
            var next = station + allowance;
            if (!ResolvedStep(station, next, allowance)) return Reject(Arithmetic($"{fold.Id}.BendAllowanceMm"));
            station = next;
        }

        // Only the projected thickness is used for this 2D section. Unit depth when b is unknown
        // has no effect on the projection and is never passed to the area or mass calculation.
        var section = Section.Rectangle(input.ThicknessMm, input.WidthMm ?? 1, 0);
        var outcome = new GeometryBuilder().Build(new ChainRequest(elements, section));
        if (outcome.Model is not { } formed)
        {
            var d = outcome.Diagnostics[0];
            return Reject(new(d.Code, DiagnosticSeverity.Error, d.Target, d.Message, d.Hint));
        }

        var zones = ImmutableArray.CreateBuilder<SheetZone>(n);
        var check = formed.StraightLength;
        for (var i = 0; i < n; i++)
        {
            var fold = input.Folds[i];
            var outer = (fold.TurnRad > 0 ? formed.RightBoundary : formed.LeftBoundary)[arcIndices[i]];
            if (ConstructZone(fold, data[i], outer, legs[i].EndMm, legs[i + 1].StartMm, out var zone) is { } error)
                return Reject(error);
            zones.Add(zone!);
            check += data[i].Flat.BendAllowanceMm;
        }
        if (!Consistent(check, station)) return Reject(Arithmetic(nameof(SheetStripResult.FlatLengthMm)));

        var area = input.WidthMm * station;
        if (area is double a && (!Positive(a) || double.IsSubnormal(a) || double.IsSubnormal(input.WidthMm!.Value)))
            return Reject(Arithmetic(nameof(SheetStripResult.AreaMm2)));
        var diagnostics = ImmutableArray.CreateBuilder<CalculationDiagnostic>();
        var mass = Mass(input, station, diagnostics);
        return CalculationOutcome<SheetStripResult>.Profiled(Method, new(input.ThicknessMm, station,
            input.WidthMm, area, mass, legs.MoveToImmutable(), zones.MoveToImmutable(), formed, input.Density,
            diagnostics.ToImmutable()));
    }

    private static CalculationDiagnostic Duplicate(string id) =>
        Basis(id, "Назначьте каждой полке и каждому гибу отдельный идентификатор.");

    private static CalculationDiagnostic? Resolve(SheetStripInput input, SheetFold fold, SheetTableResolver profiles,
        out Resolved? resolved)
    {
        resolved = null;
        if (!ValidTurn(fold.TurnRad)) return Angle(nameof(fold.TurnRad));
        if (!NonNegative(fold.InsideRadiusMm)) return Radius(nameof(fold.InsideRadiusMm));
        var conditions = fold.Conditions ?? input.Conditions;
        var stock = input.Conditions;
        if (conditions.Material != stock.Material || conditions.MaterialState != stock.MaterialState ||
            conditions.Section != stock.Section || conditions.Orientation != stock.Orientation)
            return Scope(nameof(fold.Conditions), "На одном из гибов изменено условие исходной полосы.",
                "Согласуйте материал, состояние, сечение и ориентацию по всей детали.");

        var rule = fold.Rule;
        SheetTableEvidence? evidence = null;
        if (fold.Table is { } table)
        {
            if (rule is not null)
                return Scope(nameof(fold.Table), "Одновременно выбраны правило и таблица для одной зоны.",
                    "Оставьте только один метод на гиб.");
            if (profiles.Resolve(table, fold, conditions, input.ThicknessMm, out rule, out evidence) is { } problem)
                return problem with { Parameter = $"Table.{problem.Parameter}" };
        }
        if (rule is null) return Missing(nameof(fold.Rule));
        var zone = SheetBend.CalculateZone(rule, conditions, input.ThicknessMm, fold.InsideRadiusMm, fold.TurnRad);
        if (zone.Value is not { } flat) return zone.Diagnostics[0];
        if (profiles.CheckRule(rule) is { } conflict) return conflict;
        var setback = SheetPrecision.Setback.For(fold.InsideRadiusMm, input.ThicknessMm, fold.TurnRad);
        if (evidence is { IsInterpolated: true } e && e.Lower.Value != e.Upper.Value)
        {
            var eValue = SheetPrecision.InterpolationError(e.Lower.Value, e.Upper.Value);
            var eAllowance = e.Profile.Quantity switch
            {
                SheetTableQuantity.KFactor => eValue * input.ThicknessMm * Math.Abs(fold.TurnRad),
                SheetTableQuantity.BendDeduction => eValue + 2 * setback.Error,
                _ => eValue
            };
            if (!SheetPrecision.KnownLength(flat.BendAllowanceMm, eAllowance))
                return Arithmetic(nameof(SheetFlat.BendAllowanceMm));
        }
        resolved = new(flat, zone.Method, evidence, setback);
        return null;
    }

    private static double? Mass(SheetStripInput input, double length,
        ImmutableArray<CalculationDiagnostic>.Builder diagnostics)
    {
        if (input.WidthMm is not double width)
        {
            diagnostics.Add(new("BC-001", DiagnosticSeverity.Warning, nameof(input.WidthMm),
                "Площадь развёртки и масса недоступны без ширины.", "Укажите ширину полосы в мм."));
            return null;
        }
        var section = MassSection.Rectangle(width, input.ThicknessMm);
        if (MassCalculation.SectionArea(section, out var area) is { } problem)
        {
            diagnostics.Add(problem);
            return null;
        }
        var blank = new BlankInput(length, section, [], input.Density,
            MaterialId: input.Conditions.Material, MaterialState: input.Conditions.MaterialState);
        return MassCalculation.Calculate(blank, area, null, false, diagnostics).ProductKg;
    }
}

