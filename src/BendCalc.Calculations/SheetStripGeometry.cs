using BendCalc.Geometry;
using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

public static partial class SheetStrip
{
    private static CalculationDiagnostic? Straighten(SheetLeg leg, double start, SheetPrecision.Setback incoming,
        SheetPrecision.Setback outgoing, out SheetStraight? result)
    {
        result = null;
        var key = $"{leg.Id}.LengthMm";
        if (!NonNegative(leg.LengthMm)) return Length(key, "≥ 0");
        if (leg.Reference == FlangeReference.Tangencies) incoming = outgoing = default;
        else if (leg.Reference != FlangeReference.OutsideVirtualApex)
            return Basis($"{leg.Id}.Reference", "Задайте полку по касаниям или в проекции до наружных вершин.");
        var left = incoming.Length;
        var right = outgoing.Length;

        // Error-free FastTwoSum of the two non-negative setbacks. The residual must not
        // turn a negative interval into a permissible shared station when the sum rounds down.
        var large = Math.Max(left, right);
        var small = Math.Min(left, right);
        var set = large + small;
        if (!double.IsFinite(set)) return Arithmetic(key);
        var error = small - (set - large);
        var residual = (leg.LengthMm - set) - error;
        if (!SheetPrecision.KnownLength(residual, incoming.Error + outgoing.Error))
            return Arithmetic(key);
        if (residual < 0 || (residual == 0 && !leg.AllowZeroStraight))
            return new("BC-005", DiagnosticSeverity.Error, key,
                residual < 0 ? "После снятия отступов зоны перекрываются или выходят за торец."
                    : "Прямой участок исчезает; общая точка касания не задана явно.",
                "Увеличьте размер, проверьте базу и радиусы либо явно задайте допустимую нулевую прямую.",
                set, "мм");
        if ((large > 0 && leg.LengthMm - large == leg.LengthMm) ||
            (small > 0 && leg.LengthMm - small == leg.LengthMm))
            return Arithmetic(key);
        var end = start + residual;
        if (residual != 0 && !ResolvedStep(start, end, residual)) return Arithmetic(key);
        result = new(leg.Id, leg.LengthMm, leg.Reference, left, right, residual, start, end);
        return null;
    }

    private static CalculationDiagnostic? ConstructZone(SheetFold fold, Resolved resolved, Segment outer,
        double start, double end, out SheetZone? result)
    {
        result = null;
        var flat = resolved.Flat;
        var center = start + flat.BendAllowanceMm / 2;
        if (!(start < center && center < end) || !Consistent(center - start, flat.BendAllowanceMm / 2) ||
            !Consistent(end - center, flat.BendAllowanceMm / 2))
            return Arithmetic($"{fold.Id}.CenterMm");

        // The two adjacent outer edges belong to THIS bend, even when the next one
        // turns the other way. Construct the apex independently from both tangencies.
        var a = Advance(outer.Start, outer.StartHeadingRadians, flat.SetbackMm);
        var b = Advance(outer.End, outer.EndHeadingRadians, -flat.SetbackMm);
        if (!double.IsFinite(a.X) || !double.IsFinite(a.Y) || !double.IsFinite(b.X) || !double.IsFinite(b.Y) ||
            a == outer.Start || b == outer.End ||
            !Consistent(double.Hypot(a.X - outer.Start.X, a.Y - outer.Start.Y), flat.SetbackMm) ||
            !Consistent(double.Hypot(a.X - outer.End.X, a.Y - outer.End.Y), flat.SetbackMm) ||
            double.Hypot(a.X - b.X, a.Y - b.Y) > Math.Max(1e-8, 1e-10 * flat.SetbackMm))
            return Arithmetic($"{fold.Id}.OuterVirtualApex");

        result = new(fold.Id, fold.InsideRadiusMm, fold.TurnRad, flat.SetbackMm, flat.BendAllowanceMm,
            flat.BendDeductionMm, start, center, end, outer.Start, a, outer.End,
            flat.Rule, resolved.Method, resolved.Evidence);
        return null;
    }

    private static Point2 Advance(Point2 point, double heading, double length)
    {
        var (sin, cos) = Math.SinCos(heading);
        if (Math.Abs(heading) == Math.PI / 2) cos = 0;
        if (Math.Abs(heading) == Math.PI) sin = 0;
        return new(Math.FusedMultiplyAdd(length, cos, point.X), Math.FusedMultiplyAdd(length, sin, point.Y));
    }

    private static bool ResolvedStep(double start, double end, double distance) =>
        end > start && !double.IsSubnormal(distance) && Consistent(end - start, distance);

    // Geometry cross-check only. No tolerance is used to admit a negative residual,
    // an out-of-range profile or an unresolved zone.
    private static bool Consistent(double a, double b) =>
        Positive(a) && Positive(b) && Math.Abs(a - b) <= Math.Max(1e-6, 1e-10 * Math.Max(a, b));
}

