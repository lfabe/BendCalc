using static BendCalc.Geometry.GeometryRules;
using static BendCalc.Geometry.Plane;

namespace BendCalc.Geometry;

/// <summary>
/// A directed line/arc construction. No point is moved to minimize a residual.
/// The ordinary geometry builder checks the complete axis and material contour.
/// </summary>
public static class CoordinateSolver
{
    public static GeometryOutcome Solve(CoordinateRequest request, Tolerances? tolerances = null)
    {
        try
        {
            if (request is null) throw Missing("coordinates");
            return new CoordinatePlan(request, tolerances ?? new()).Solve();
        }
        catch (GeometryFault failure)
        {
            return new(null, [failure.Diagnostic]);
        }
    }
}

internal sealed partial class CoordinatePlan
{
    // Unit spacing for binary64, unlike double.Epsilon (the smallest subnormal).
    private static readonly double Spacing = Math.BitIncrement(1d) - 1;
    private readonly CoordinateRequest request;
    private readonly CoordinateStep[] steps;
    private readonly Tolerances t;
    private readonly double h;
    private readonly List<Segment> path = [];
    private Point2 point;
    private double? tangent;

    internal CoordinatePlan(CoordinateRequest request, Tolerances tolerances)
    {
        this.request = request;
        t = tolerances;
        Positive(t.PositionMm, nameof(t.PositionMm));
        if (!double.IsFinite(t.AngleRadians) || t.AngleRadians <= 0 || t.AngleRadians >= HalfPi)
            throw Angle(nameof(t.AngleRadians));
        if (request.Steps is null || request.Steps.Count == 0) throw Missing("steps");
        int limit = GeometryBuilder.MaxElements / (request.Symmetry?.AppendReversed == true ? 2 : 1);
        if (request.Steps.Count > limit || request.Pins?.Count > 2 * GeometryBuilder.MaxElements)
            throw Conflict("steps", "Превышен предел числа звеньев или привязок.");
        if (!request.Origin.Finite()) throw Size("origin");
        if (request.HeadingRadians is double a && !double.IsFinite(a)) throw Angle("heading");
        if (request.Symmetry is { } axis)
        {
            if (!axis.Origin.Finite()) throw Size("symmetry.origin");
            if (!double.IsFinite(axis.HeadingRadians)) throw Angle("symmetry.heading");
        }
        h = SectionWidth(request.Section);
        if (h <= t.PositionMm || !double.IsFinite(2 * h)) throw Size("section");
        point = request.Origin;
        tangent = request.HeadingRadians is double heading ? Heading(heading) : null;
        steps = request.Steps.ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < steps.Length; i++)
        {
            var s = steps[i];
            if (s is null || string.IsNullOrWhiteSpace(s.Id)) throw Missing($"steps[{i}].id");
            if (!ids.Add(s.Id) || (request.Symmetry?.AppendReversed == true && !ids.Add("mirror/" + s.Id)))
                throw Conflict(s.Id, "Неоднозначный идентификатор звена.");
            if (!Enum.IsDefined(s.Kind) || !Enum.IsDefined(s.Basis) ||
                (s.Branch is { } branch && !Enum.IsDefined(branch))) throw Basis(s.Id);
            if (s.End is Point2 q && !q.Finite()) throw Size(s.Id);
            if (s.LengthMm is double length) Positive(length, s.Id);
            if (s.RadiusMm is double r) AxisRadius(r, s.Basis, h, s.Id);
            else if (s.Basis != RadiusBasis.Axis) throw Basis(s.Id);
            if (s.SweepRadians is double sweep && (!double.IsFinite(sweep) ||
                Math.Abs(sweep) <= t.AngleRadians || Math.Abs(sweep) > Math.Tau)) throw Angle(s.Id);
            if (s.Kind == CoordinateKind.Line && (s.RadiusMm.HasValue || s.SweepRadians.HasValue || s.Branch.HasValue)
                || s.Kind != CoordinateKind.Line && s.LengthMm.HasValue
                || s.Kind == CoordinateKind.Fillet && (s.Branch.HasValue || s.End.HasValue))
                throw Conflict(s.Id, "Введены данные другого типа звена.");
        }
        foreach (string id in ids)
            if (id.StartsWith("left/", StringComparison.Ordinal) && ids.Contains(id[5..])
                || id.StartsWith("right/", StringComparison.Ordinal) && ids.Contains(id[6..])
                || !request.Closed && id is "cap/start" or "cap/end")
                throw Conflict(id, "Идентификатор звена совпадает с идентификатором границы или торца.");
    }

    internal GeometryOutcome Solve()
    {
        for (int i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            if (step.Kind == CoordinateKind.Arc) SolveArc(step);
            else if (step.Kind == CoordinateKind.Line) i += SolveLine(i);
            else throw Conflict(step.Id, "Скругление ставят между двумя прямыми с заданными концами.");
        }
        if (request.Symmetry is { } axis) Reflect(axis);
        var source = path.Select<Segment, ChainElement>(s => s.IsArc
            ? new Arc(s.Id, s.Radius!.Value, s.SweepRadians, Label: s.Label, Included: s.Included)
            : new Straight(s.Id, s.Length, s.Label, s.Included)).ToArray();
        var result = new GeometryBuilder().Build(new ChainRequest(source, request.Section,
            path[0].Start, path[0].StartHeadingRadians, Reverse: request.Reverse, Closed: request.Closed), t);
        if (result.Model is not { } model) return result;

        var physical = new Dictionary<string, Segment>(StringComparer.Ordinal);
        for (int i = 0; i < path.Count; i++)
        {
            var expected = path[i];
            var actual = request.Reverse ? Primitives.Reverse(model.Segments[^(i + 1)]) : model.Segments[i];
            if (actual.Id != expected.Id || !Near(actual.Start, expected.Start) || !Near(actual.End, expected.End)
                || !Aligned(actual.StartHeadingRadians, expected.StartHeadingRadians)
                || !Aligned(actual.EndHeadingRadians, expected.EndHeadingRadians)
                || Math.Abs(actual.SweepRadians - expected.SweepRadians) > t.AngleRadians
                || (expected.Center is Point2 center && (actual.Center is not Point2 c || !Near(c, center))))
                throw Join(expected.Id);
            physical.Add(actual.Id, actual);
        }
        CheckPins(physical);
        return result;
    }

    private void CheckPins(Dictionary<string, Segment> physical)
    {
        var grouped = new Dictionary<(string, bool), CoordinatePin>();
        foreach (var pin in request.Pins ?? [])
        {
            if (pin is null || string.IsNullOrWhiteSpace(pin.Id)) throw Missing("pin.id");
            if (pin.X is null && pin.Y is null && pin.HeadingRadians is null) throw Missing(pin.Id);
            var key = (pin.Id, pin.AtStart);
            if (grouped.TryAdd(key, pin)) continue;
            var previous = grouped[key];
            if (previous.X.HasValue && pin.X.HasValue || previous.Y.HasValue && pin.Y.HasValue
                || previous.HeadingRadians.HasValue && pin.HeadingRadians.HasValue)
                throw Conflict(pin.Id, "Одна компонента привязки задана несколько раз.");
            grouped[key] = previous with
            {
                X = previous.X ?? pin.X, Y = previous.Y ?? pin.Y,
                HeadingRadians = previous.HeadingRadians ?? pin.HeadingRadians
            };
        }
        foreach (var pin in grouped.Values) CheckPin(pin, physical);
    }

    private void CheckPin(CoordinatePin pin, Dictionary<string, Segment> physical)
    {
        if (!physical.TryGetValue(pin.Id, out var s))
            throw Conflict(pin.Id, "Привязка указывает на отсутствующее звено.");
        var p = pin.AtStart ? s.Start : s.End;
        double angle = pin.AtStart ? s.StartHeadingRadians : s.EndHeadingRadians;
        if (pin.X is double x && !double.IsFinite(x) || pin.Y is double y && !double.IsFinite(y))
            throw Size(pin.Id);
        if (pin.HeadingRadians is double a && !double.IsFinite(a)) throw Angle(pin.Id);
        if (!Near(p, new Point2(pin.X ?? p.X, pin.Y ?? p.Y)) ||
            pin.HeadingRadians is double check && !Aligned(angle, Heading(check)))
            throw Conflict(pin.Id, "Фиксированная координата или касательная противоречит построению.");
    }

    private void Reflect(SymmetryAxis axis)
    {
        var normal = Unit(axis.HeadingRadians).Normal();
        // Translate the reference once. Repeated subtraction of a remote axis
        // origin can erase an entire local displacement before the projection.
        var reference = path[0].Start;
        var reflectedOrigin = reference - Offset(reference - axis.Origin);
        Point2 Offset(Point2 delta)
        {
            double x = delta.X * normal.X, y = delta.Y * normal.Y;
            // Bound loss from trigonometry, products, cancellation in the
            // projection and doubling for reflection. A large coordinate along
            // an exactly horizontal or vertical axis has zero contribution.
            double scale = Math.Abs(x) + Math.Abs(y);
            if (!double.IsFinite(scale) || 16 * Spacing * scale > t.PositionMm)
                throw Precision();
            return normal * (2 * Math.FusedMultiplyAdd(delta.X, normal.X, y));
        }
        Point2 Map(Point2 p)
        {
            var delta = p - reference;
            var mirrored = delta - Offset(delta);
            var value = reflectedOrigin + mirrored;
            if (!value.Finite() || !Near(value - reflectedOrigin, mirrored) ||
                !Near(mirrored - Offset(mirrored), delta)) throw Precision();
            return value;
        }
        static GeometryFault Precision() => new("BC-013", "symmetry.origin",
            "Не удаётся подтвердить точность отражения относительно указанной оси.",
            "Выберите опорную точку той же оси ближе к детали.");
        double MapHeading(double a) => Heading(2 * Heading(axis.HeadingRadians) - a);

        int count = path.Count;
        for (int i = 0; i < count; i++)
        {
            var s = path[axis.AppendReversed ? count - 1 - i : i];
            var reflected = s with
            {
                Id = axis.AppendReversed ? "mirror/" + s.Id : s.Id,
                Start = Map(s.Start), End = Map(s.End),
                Center = s.Center is Point2 c ? Map(c) : null,
                StartHeadingRadians = MapHeading(s.StartHeadingRadians),
                EndHeadingRadians = MapHeading(s.EndHeadingRadians),
                SweepRadians = -s.SweepRadians
            };
            if (axis.AppendReversed) Append(Primitives.Reverse(reflected));
            else path[i] = reflected;
        }
    }

    private void Append(Segment s)
    {
        if (!Near(point, s.Start) || tangent is double a && !Aligned(s.StartHeadingRadians, a)) throw Join(s.Id);
        path.Add(s);
        point = s.End;
        tangent = s.EndHeadingRadians;
    }

    private bool Near(Point2 p, Point2 q) => (p - q).Norm() <= t.PositionMm;
    private bool Aligned(double a, double b) => Math.Abs(Heading(a - b)) <= t.AngleRadians;
    private static GeometryFault Conflict(string id, string reason) =>
        new("BC-004", id, reason, "Проверьте ведущие параметры, порядок звеньев и дополнительные условия.");
    private static GeometryFault Need(string id, string reason) =>
        new("BC-001", id, reason, "Задайте недостающее условие, не меняя остальные привязки.");
}
