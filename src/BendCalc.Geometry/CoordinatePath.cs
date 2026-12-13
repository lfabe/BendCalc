using static BendCalc.Geometry.GeometryRules;
using static BendCalc.Geometry.Plane;

namespace BendCalc.Geometry;

internal sealed partial class CoordinatePlan
{
    private (Point2 Direction, double Length) Chord(Point2 start, Point2 end, string id)
    {
        var delta = end - start;
        double d = delta.Norm();
        if (!double.IsFinite(d) || d <= t.PositionMm) throw Size(id);
        return (new(delta.X / d, delta.Y / d), d);
    }

    // Returns the number of additional source steps consumed (the following fillet, if any).
    private int SolveLine(int i)
    {
        var line = steps[i];
        var fillet = i + 1 < steps.Length && steps[i + 1].Kind == CoordinateKind.Fillet ? steps[i + 1] : null;
        if (line.End is not Point2 target)
        {
            if (fillet is not null) throw Need(line.Id, "Укажите координаты виртуальной вершины.");
            if (line.LengthMm is not double length || tangent is not double theta)
                throw Need(line.Id, "Прямой нужен конец или длина и направление.");
            Append(Primitives.Line(new Straight(line.Id, length, line.Label, line.Included), point, theta, t));
            return 0;
        }

        // Use the full, untrimmed edge to derive its direction. Computing it from
        // the remaining chord would flip the direction if two fillets crossed.
        var anchor = i > 1 && steps[i - 1].Kind == CoordinateKind.Fillet
            ? steps[i - 2].End!.Value : point;
        var (u, full) = Chord(anchor, target, line.Id);
        double used = (point - anchor).Norm();
        double heading = Math.Atan2(u.Y, u.X);
        if (tangent is double previous && !Aligned(heading, previous)) throw Join(line.Id);
        double trim = 0, turn = 0, radius = 0;
        Point2 direction = default;
        if (fillet is not null)
        {
            if (i + 2 >= steps.Length || steps[i + 2].Kind != CoordinateKind.Line ||
                steps[i + 2].End is not Point2 beyond)
                throw Need(fillet.Id, "Скруглению нужна следующая прямая с конечной точкой.");
            if (fillet.RadiusMm is not double input) throw Need(fillet.Id, "Не задан радиус скругления.");
            radius = AxisRadius(input, fillet.Basis, h, fillet.Id);
            var next = Chord(target, beyond, steps[i + 2].Id);
            direction = next.Direction;
            turn = Math.Atan2(u.Cross(direction), u.Dot(direction));
            if (Math.Abs(turn) <= t.AngleRadians || Math.PI - Math.Abs(turn) <= t.AngleRadians)
                throw Angle(fillet.Id);
            if (fillet.SweepRadians is double angle && Math.Abs(angle - turn) > t.AngleRadians)
                throw Conflict(fillet.Id, "Заданный поворот не соответствует углу прямых.");
            trim = radius * Math.Tan(Math.Abs(turn) / 2);
            if (!double.IsFinite(trim) || next.Length - trim <= t.PositionMm) throw Gap(steps[i + 2].Id);
        }

        double remaining = full - used - trim;
        if (!(remaining > t.PositionMm)) throw Gap(line.Id);
        if (line.LengthMm is double control && Math.Abs(control - remaining) > t.PositionMm)
            throw Conflict(line.Id, "Длина между касаниями не совпадает с заданной.");
        var straight = Primitives.Line(new Straight(line.Id, remaining, line.Label, line.Included),
            point, tangent ?? heading, t);
        if (!Near(straight.End, target - u * trim)) throw Join(line.Id);
        Append(straight);
        if (fillet is null) return 0;
        var rounded = Bend(fillet, radius, turn, straight.EndHeadingRadians, false);
        if (!Near(rounded.End, target + direction * trim) ||
            !Aligned(rounded.EndHeadingRadians, Math.Atan2(direction.Y, direction.X))) throw Join(fillet.Id);
        Append(rounded);
        return 1;
    }

    private void SolveArc(CoordinateStep s)
    {
        bool ring = request.Closed && steps.Length == 1 && request.Symmetry?.AppendReversed != true;
        double? givenRadius = s.RadiusMm is double raw ? AxisRadius(raw, s.Basis, h, s.Id) : null;
        double radius, sweep, heading;
        if (s.End is not Point2 target || (ring && Near(point, target)))
        {
            if (!givenRadius.HasValue || !s.SweepRadians.HasValue || !tangent.HasValue)
                throw Need(s.Id, "Без отдельной конечной точки нужны радиус, поворот и начальная касательная.");
            radius = givenRadius.Value;
            sweep = s.SweepRadians.Value;
            heading = tangent.Value;
        }
        else
        {
            var (v, chord) = Chord(point, target, s.Id);
            if (tangent is double known)
            {
                // v is the UNIT chord. Its signed projection on the left normal
                // fixes the center side. atan2 retains turns greater than pi.
                heading = known;
                var u = Unit(known);
                double sin = u.Cross(v);
                if (Math.Abs(sin) <= Math.Sin(t.AngleRadians / 2))
                    throw Conflict(s.Id, "Хорда вдоль касательной не задаёт устойчивый конечный радиус.");
                double cosine = u.Dot(v);
                radius = chord / (2 * Math.Abs(sin));
                sweep = 2 * Math.Atan2(sin, cosine);
                // At a diameter the normalized dot product can land on either
                // side of zero. Do not turn a specified pi into pi + one ULP.
                if (s.SweepRadians is double control && Math.Abs(control - sweep) <= t.AngleRadians
                    && (Math.Abs(control) == Math.PI || Math.Abs(cosine) <= 8 * Spacing))
                {
                    sweep = control;
                    if (Math.Abs(control) == Math.PI) radius = chord / 2;
                }
                else if (Math.Abs(cosine) <= 8 * Spacing)
                {
                    // Independent check in the input frame, before unit-vector
                    // normalization. This is equality, not a tolerance snap.
                    var chordVector = target - point;
                    int sign = Math.Sign(sin);
                    double perpendicular = Math.Atan2(-sign * chordVector.X, sign * chordVector.Y);
                    if (Heading(known - perpendicular) == 0)
                    {
                        sweep = sign * Math.PI;
                        radius = chord / 2;
                    }
                    else if (s.Branch.HasValue)
                        throw Conflict(s.Id, "Ветвь у полуокружности численно неразличима. Укажите знаковый охват.");
                }
            }
            else
            {
                if (s.SweepRadians is double angle)
                {
                    if (Math.Abs(angle) >= Math.Tau - t.AngleRadians) throw Angle(s.Id);
                    sweep = angle;
                    radius = chord / (2 * Math.Sin(Math.Abs(angle) / 2));
                }
                else
                {
                    if (givenRadius is not double chosen)
                        throw Need(s.Id, "Для двух точек нужна касательная, поворот или радиус с ветвью.");
                    if (s.Branch is not ArcBranch branch)
                        throw Conflict(s.Id, "Две точки и радиус не задают сторону центра и направление обхода.");
                    radius = chosen;
                    double half = chord / 2;
                    if (half > radius) throw Conflict(s.Id, "Длина хорды превышает диаметр дуги.");
                    // A radius indistinguishable from the half-chord loses the
                    // center offset in asin(half/r). Do not infer a center side.
                    if (half < radius && radius - half <= 4 * Spacing * radius)
                        throw Conflict(s.Id, "Отступ центра от хорды неразличим. Укажите касательную или охват.");
                    double ratio = half / radius;
                    double small = 2 * Math.Atan2(ratio, Math.Sqrt((radius - half) / radius * (1 + ratio)));
                    bool major = branch is ArcBranch.ClockwiseMajor or ArcBranch.CounterclockwiseMajor;
                    sweep = major ? Math.Tau - small : small;
                    if (branch is ArcBranch.ClockwiseMinor or ArcBranch.ClockwiseMajor) sweep = -sweep;
                }
                heading = Heading(Math.Atan2(v.Y, v.X) - sweep / 2);
            }
        }
        if (givenRadius is double r && Math.Abs(r - radius) > t.PositionMm ||
            s.SweepRadians is double q && Math.Abs(q - sweep) > t.AngleRadians)
            throw Conflict(s.Id, "Касательная, конец, радиус или охват дуги несовместимы.");
        if (s.Branch is ArcBranch requested && (Math.Abs(sweep) == Math.Tau || requested != Classify(sweep)
            || s.SweepRadians is double specified && requested != Classify(specified)))
            throw Conflict(s.Id, "Выбранная ветвь противоречит направлению или охвату дуги.");
        var arc = Bend(s, radius, sweep, heading, ring);
        if (s.End is Point2 end && !Near(arc.End, end)) throw Join(s.Id);
        Append(arc);
    }

    private Segment Bend(CoordinateStep step, double radius, double sweep, double heading, bool ring) =>
        Primitives.Bend(new Arc(step.Id, radius, sweep, Label: step.Label, Included: step.Included),
            point, heading, h, false, ring, t);

    private static ArcBranch Classify(double sweep) => sweep switch
    {
        > Math.PI => ArcBranch.CounterclockwiseMajor,
        > 0 => ArcBranch.CounterclockwiseMinor,
        < -Math.PI => ArcBranch.ClockwiseMajor,
        _ => ArcBranch.ClockwiseMinor
    };
}
