using System.Collections.Immutable;
using BendCalc.Calculations;
using BendCalc.Infrastructure.Export;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

internal static class WindingPresenter
{
    internal static IReadOnlyList<MethodInput> Fields(MethodCard card)
    {
        List<MethodInput> items = [];
        if (card == WindingCalculation.Ring || card == WindingCalculation.CircularArc)
        {
            items.Add(new("radius", "R · Радиус оси", "мм", "10"));
            if (card == WindingCalculation.CircularArc) items.Add(new("sweep", "q · Поворот со знаком", "°", "-180"));
        }
        else if (card == WindingCalculation.Archimedean)
        {
            items.AddRange([new("radius", "r₀ · Начальный радиус", "мм", "20"),
                new("rate", "b · Изменение радиуса", "мм/рад", Raw(3 / Math.PI)),
                new("sweep", "q · Поворот со знаком", "°", "720"),
                new("precision", "Абсолютная точность", "мм", "0,000001"),
                new("panels", "Лимит интервалов", "шт.", "65536")]);
        }
        else if (card == WindingCalculation.Helix)
        {
            items.AddRange([new("diameter", "D · Осевой диаметр", "мм", "20"),
                new("pitch", "p · Шаг со знаком", "мм", "15"), new("turns", "n · Число витков", "вит.", "2,5"),
                new("straight0", "Прямая в начале", "мм", "0"), new("transition0", "Начальный переход", "мм", "0"),
                new("transition1", "Конечный переход", "мм", "0"), new("straight1", "Прямая в конце", "мм", "0")]);
        }
        else throw new ArgumentException("Неизвестный вид навивки.");
        items.Add(new("wire", "d · Диаметр проволоки", "мм", card == WindingCalculation.Helix ? "6" : "2"));
        items.Add(new("azimuth", "Начальный азимут от +X к +Y", "°", "0"));
        return items;
    }

    internal static MethodView Evaluate(MethodCard card, IReadOnlyDictionary<string, double> values, bool example)
    {
        double Angle(string key) => double.DegreesToRadians(values[key]);
        double wire = values["wire"], azimuth = Angle("azimuth");
        WindingInput input;
        if (card == WindingCalculation.Ring) input = new RingInput(values["radius"], wire, azimuth);
        else if (card == WindingCalculation.CircularArc)
            input = new CircularArcInput(values["radius"], Angle("sweep"), wire, azimuth);
        else if (card == WindingCalculation.Archimedean)
        {
            double n = values["panels"];
            if (Math.Truncate(n) != n || n is < 2 or > WindingCalculation.MaximumPanels)
                return new([], [new("BC-002", "Интегрирование", "Недопустимый лимит интервалов.",
                    $"Введите целое число от 2 до {WindingCalculation.MaximumPanels}.")], example, "");
            input = new ArchimedeanInput(values["radius"], values["rate"], Angle("sweep"), wire, azimuth,
                values["precision"], (int)n);
        }
        else if (card == WindingCalculation.Helix)
            input = new HelixInput(values["diameter"], values["pitch"], values["turns"], wire, azimuth,
                new(values["straight0"], values["straight1"], values["transition0"], values["transition1"]));
        else throw new ArgumentException("Некорректный вид кривой.");

        var result = WindingCalculation.Calculate(input);
        var issues = result.Diagnostics.Select(d => new Notice(d.Code, d.Parameter,
            d.Reason + (d.ObservedValue is double v ? $" Контрольное наблюдение: {Raw(v)} {d.Unit}." : ""), d.Correction))
            .ToArray();
        if (result.Value is not { } curve) return new([], issues, example, "");

        List<Output> outputs = [new("Общая длина по оси", curve.TotalLengthMm)];
        if (input is HelixInput)
        {
            outputs.AddRange([new("Винтовая часть", curve.CurveLengthMm),
                new("Концевые прямые", curve.StraightLengthMm), new("Переходные участки", curve.TransitionLengthMm),
                new("Подъём со знаком", curve.RiseMm)]);
        }
        if (input is ArchimedeanInput)
            outputs.AddRange([new("Конечный радиус", curve.EndRadiusMm), new("Интервалы интегрирования", curve.IntegrationPanels, "шт.")]);
        outputs.Add(new("Минимальный радиус кривизны", curve.MinimumCurvatureRadiusMm));
        if (curve.MinimumTurnDistanceMm is double separation) outputs.Add(new("Dmin · Расстояние по точкам оси", separation));
        if (curve.ClosestParameterGapRad is double gap) outputs.Add(new("Угловой разнос при Dmin", gap, "рад"));
        if (curve.CenterlineMarginMm is double margin) outputs.Add(new("Dmin − d · Показатель оси, не зазор", margin));
        if (curve.CriticalDiskRadiusMm is double limit) outputs.Add(new("Критический радиус нормального диска", limit));
        outputs.Add(new("Оценка погрешности длины", curve.EstimatedErrorMm));
        var description = (curve.IsClosed ? "Замкнутое кольцо" : "Открытая линия") +
            " · геометрия без технологической поправки. Не расчёт жёсткости или ресурса.";
        var line = new CurveStroke(card.Id, curve.Waypoints.Select(p => new ViewPoint(p.X, p.Y, p.Z)).ToImmutableArray());
        var scene = new CurveScene([line], input is not HelixInput, input is HelixInput
            ? "Ось винтовой части. Положения прямых и переходов не заданы и не проверены."
            : "Ось кривой. Точки эскиза не участвуют в расчёте длины.");
        return new(outputs, issues, example, description)
        {
            Winding = curve, Scene = scene, WindingInput = input,
            Substitution = Formula(input, curve), PointText = $"Начало: {Point(curve.Start)} мм\nКонец: {Point(curve.End)} мм"
        };
    }

    internal static string Point(WindingPoint p) => $"X {Raw(p.X)}; Y {Raw(p.Y)}; Z {Raw(p.Z)}";

    private static string Formula(WindingInput input, WindingResult r) => input switch
    {
        RingInput x => $"2π × {Raw(x.AxisRadiusMm)} мм = {Raw(r.TotalLengthMm)} мм",
        CircularArcInput x => $"{Raw(x.AxisRadiusMm)} мм × |{Raw(x.SweepRad)} рад| = {Raw(r.TotalLengthMm)} мм",
        ArchimedeanInput x => $"r(s) = {Raw(x.StartRadiusMm)} мм + ({Raw(x.RadialRateMmPerRad)} мм/рад) × s; " +
            $"от 0 до {Raw(x.SweepRad)} рад. Интеграл по оси ≈ {Raw(r.TotalLengthMm)} мм.",
        HelixInput x => $"{Raw(x.Turns)} × √((π × {Raw(x.AxisDiameterMm)} мм)² + ({Raw(x.PitchMm)} мм)²) " +
            $"= {Raw(r.CurveLengthMm)} мм. С концами: {Raw(r.CurveLengthMm)} + {Raw(r.StraightLengthMm)} + " +
            $"{Raw(r.TransitionLengthMm)} = {Raw(r.TotalLengthMm)} мм",
        _ => throw new ArgumentException("Неизвестная кривая.")
    };

    internal static ReportSketch? Sketch(MethodView value)
    {
        if (value.Winding is not { } core || value.Scene is not { } scene) return null;
        if (value.WindingInput is RingInput or CircularArcInput)
        {
            var r = core.EndRadiusMm;
            if (r < 1e-9 || r > 1e12) return null;
            var sweep = value.WindingInput is CircularArcInput arc ? arc.SweepRad : Math.Tau;
            var segment = ReportSegment.Arc(core.Start.X, core.Start.Y, core.End.X, core.End.Y, r, 0, 0, sweep);
            var b = CurveScene.ArcEnvelope(new(core.Start.X, core.Start.Y), new(core.End.X, core.End.Y), default, r, sweep);
            if (Math.Max(b.Width, b.Height) < 1e-9) return null;
            return new(b.MinX, b.MinY, b.MaxX, b.MaxY, [segment])
            {
                ProjectionNote = core.IsClosed ? "Плоская ось XY. Замкнутое кольцо."
                    : "Плоская ось XY. Открытая дуга с радиальными плоскостями реза."
            };
        }
        return scene.Illustration((scene.Planar ? "Плоская спираль XY. " : "Аксонометрия винтовой части без концов. ") +
            "Точки только для показа; расчёт длины независим.");
    }
}
