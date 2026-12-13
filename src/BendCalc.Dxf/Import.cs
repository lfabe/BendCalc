using BendCalc.Geometry;

namespace BendCalc.Dxf;

public static partial class DxfExchange
{
    /// <summary>
    /// Import exactly the selected model-space entity IDs. When Confirmed is false, Trace is
    /// a preview only and Model is null. Boundary side is relative to the directed Trace.
    /// </summary>
    public static DxfImportResult Import(DxfDocument document, DxfSelection selection)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(selection);
        var diagnostics = new List<DxfDiagnostic>();
        IReadOnlyList<DxfTrace> trace = [];
        var units = document.UnsupportedScale ? null : document.Units ?? selection.Units;
        double? planeZ = null;
        bool? pathClosed = null;
        DxfImportResult Result(GeometryModel? model = null) =>
            new(model, diagnostics.AsReadOnly(), units, planeZ, trace, document.SourceSha256) { Closed = pathClosed };

        try
        {
            if (!document.IsReadable)
            {
                diagnostics.AddRange(document.Diagnostics);
                return Result();
            }
            if (document.UnsupportedScale)
                throw new DxfProblem("В файле заданы известные, но неподдерживаемые единицы.", target: "$INSUNITS",
                    code: "BC-014", hint: "Пересохраните чертёж в поддерживаемых единицах, не подменяя масштаб.");
            if (units is null || !Enum.IsDefined(units.Value) ||
                (selection.Units is not null && selection.Units != units))
                throw new DxfProblem("Не определены единицы или они противоречат $INSUNITS.", target: "$INSUNITS",
                    code: "BC-014", hint: "Подтвердите единицы исходного файла до расчёта.");
            if (!Enum.IsDefined(selection.Kind))
                throw new DxfProblem("Не задана ось или конкретная сторона контура.", target: "kind");
            if (selection.Section is null)
                throw new DxfProblem("Не задано сечение.", target: "section", code: "BC-001");

            double factor = Scale(units.Value);
            var t = new Tolerances();
            var chosen = UniqueIds(selection.EntityIds, "selection");
            var omitted = UniqueIds(selection.ConfirmedOmissions ?? [], "omissions");
            if (chosen.Count == 0 || chosen.Count > MaxEntities || !omitted.IsSubsetOf(chosen))
                throw new DxfProblem("Требуется явный выбор объектов и подтверждение исключений из этого выбора.",
                    target: "selection");
            var edges = new List<Edge>();
            int included = 0;
            bool declaredClosed = false;
            foreach (var entry in document.Entries)
            {
                var e = entry.Entity;
                if (!chosen.Remove(e.Id)) continue;
                if (!e.ModelSpace) throw new DxfProblem("Объект не из пространства модели.", e.Line, e.Id);
                if (omitted.Contains(e.Id))
                {
                    diagnostics.Add(new("BC-015", e.Id, "Объект исключён из выбранной цепочки: " + (e.Issue ?? e.Kind),
                        "Частичный результат не представляет полную деталь.", false, e.Line));
                    continue;
                }
                if (!e.Supported)
                {
                    diagnostics.Add(new("BC-015", e.Id, e.Issue!,
                        "Исправьте объект либо подтвердите его исключение из частичного расчёта.", true, e.Line));
                    continue;
                }

                double z = e.PlaneZ!.Value * factor;
                if (!double.IsFinite(z) || (planeZ.HasValue && Math.Abs(z - planeZ.Value) > t.PositionMm))
                    throw new DxfProblem("Объекты не лежат в одной плоскости.", e.Line, e.Id);
                planeZ ??= z;
                if (edges.Count + entry.Edges.Count > GeometryBuilder.MaxElements)
                    throw new DxfProblem("Превышен предел сложности выбранной цепочки.", e.Line, e.Id);
                ++included;
                declaredClosed |= e.DeclaredClosed;
                edges.AddRange(entry.Edges.Select(edge => ToMm(edge, factor)));
            }
            if (chosen.Count != 0) throw new DxfProblem("В выборе присутствует неизвестный идентификатор.", target: chosen.First());
            if (diagnostics.Any(d => d.IsError)) return Result();
            if (edges.Count == 0) throw new DxfProblem("После исключений нет цепочки для расчёта.", target: "selection");

            var (path, closed) = PathOrder.Arrange(edges, selection.Reverse, t);
            if (included == 1 && closed != declaredClosed)
                throw new DxfProblem("Совпадение концов противоречит признаку замыкания объекта.",
                    target: path[0].EntityId, hint: "Проверьте открытый или замкнутый тип объекта в исходном чертеже.");
            pathClosed = closed;
            trace = Array.AsReadOnly(path.Select(e =>
                new DxfTrace(e.EntityId, e.Id, e.Index, e.Reversed, e.Start, e.End, e.Sweep)
                {
                    CenterMm = e.Center, RadiusMm = e.Center is null ? null : e.Radius,
                    StartHeadingRadians = Math.IEEERemainder(e.Heading, Math.Tau)
                }).ToArray());
            if (!selection.Confirmed)
                throw new DxfProblem("Не подтверждены выбранная цепочка и её назначение.", target: "confirmation",
                    hint: "Проверьте единицы, плоскость, направление и сторону относительно обхода.");

            var model = Resolve(path, selection, closed, t);
            return Result(omitted.Count == 0 ? model : model with { IsPartial = true });
        }
        catch (DxfProblem problem)
        {
            diagnostics.Add(problem.Diagnostic);
            return Result();
        }
    }

    private static HashSet<string> UniqueIds(IReadOnlyList<string>? ids, string target)
    {
        if (ids is null || ids.Count > MaxEntities) throw new DxfProblem("Некорректный список объектов.", target: target);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in ids)
            if (string.IsNullOrWhiteSpace(id) || !result.Add(id))
                throw new DxfProblem("Пустой или повторный идентификатор.", target: target);
        return result;
    }

    private static double Scale(DxfUnit unit) => unit switch
    {
        DxfUnit.Millimeters => 1, DxfUnit.Centimeters => 10, DxfUnit.Meters => 1000,
        DxfUnit.Inches => 25.4, DxfUnit.Feet => 304.8,
        _ => throw new DxfProblem("Неизвестные единицы.", code: "BC-014")
    };

    private static Edge ToMm(Edge e, double factor)
    {
        var scaled = e with
        {
            Start = e.Start * factor, End = e.End * factor, Center = e.Center * factor, Radius = e.Radius * factor
        };
        static bool Finite(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y);
        if (!Finite(scaled.Start) || !Finite(scaled.End) || !double.IsFinite(scaled.Radius) ||
            (scaled.Center is Point2 center && !Finite(center)))
            throw new DxfProblem("Переполнение при переводе в миллиметры.", target: e.Id);
        return scaled;
    }

    private static GeometryModel Resolve(Edge[] path, DxfSelection selection, bool closed, Tolerances t)
    {
        int side = selection.Kind switch
        {
            DxfPathKind.LeftBoundary => 1, DxfPathKind.RightBoundary => -1, _ => 0
        };
        var elements = new ChainElement[path.Length];
        for (int i = 0; i < path.Length; ++i)
        {
            var e = path[i];
            if (e.Center is null)
            {
                elements[i] = new Straight(e.Id, PathOrder.Distance(e.Start, e.End));
                continue;
            }
            // Relative to traversal, the same edge changes from inner to outer at a Z bend.
            var basis = side == 0 ? RadiusBasis.Axis :
                Math.Sign(e.Sweep) == side ? RadiusBasis.Inner : RadiusBasis.Outer;
            elements[i] = new Arc(e.Id, e.Radius, e.Sweep, basis);
        }

        var first = path[0];
        var input = new ChainRequest(elements, selection.Section, first.Start, first.Heading, Closed: closed);
        var model = Checked(input, t);
        if (side != 0)
        {
            // Geometry owns section projection. The preliminary axis above has the correct
            // radii and lengths but starts on the source boundary; move it to its true origin.
            var normal = new Point2(-Math.Sin(first.Heading), Math.Cos(first.Heading));
            model = Checked(input with { Origin = first.Start - normal * (side * model.HalfWidth) }, t);
        }
        var actual = side switch { 1 => model.LeftBoundary, -1 => model.RightBoundary, _ => model.Segments };
        for (int i = 0; i < path.Length; ++i)
        {
            var source = path[i];
            var rebuilt = actual[i];
            if (PathOrder.Distance(source.Start, rebuilt.Start) > t.PositionMm ||
                PathOrder.Distance(source.End, rebuilt.End) > t.PositionMm ||
                Math.Abs(source.Sweep - rebuilt.SweepRadians) > t.AngleRadians ||
                Math.Abs(source.Radius - (rebuilt.Radius ?? 0)) > t.PositionMm ||
                source.Center.HasValue != rebuilt.Center.HasValue ||
                source.Center is Point2 c && PathOrder.Distance(c, rebuilt.Center!.Value) > t.PositionMm)
                throw new DxfProblem("Обратное построение не воспроизводит исходный объект.", target: source.Id,
                    code: "BC-006", hint: "Проверьте радиусы, ориентацию, координаты и размерную базу.");
        }
        return model;
    }

    private static GeometryModel Checked(ChainRequest input, Tolerances t)
    {
        var result = new GeometryBuilder().Build(input, t);
        if (result.Model is { } model) return model;
        var error = result.Diagnostics[0];
        throw new DxfProblem(error.Message, target: error.Target, code: error.Code, hint: error.Hint);
    }
}
