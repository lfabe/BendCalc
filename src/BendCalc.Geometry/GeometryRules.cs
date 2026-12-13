namespace BendCalc.Geometry;

internal sealed class GeometryFault(string code, string target, string message, string hint) : Exception(message)
{
    public GeometryDiagnostic Diagnostic { get; } = new(code, target, message, hint);
}

internal static class GeometryRules
{
    internal static GeometryFault Missing(string key) =>
        new("BC-001", key, "Не задан обязательный параметр.", "Укажите значение или выберите другую схему.");

    internal static GeometryFault Size(string key) =>
        new("BC-002", key, "Недопустимый размер или положение.",
            "Проверьте единицы, положительность размеров и конечность координат.");

    internal static GeometryFault Angle(string key) =>
        new("BC-003", key, "Недопустимый угол или радиус.",
            "Проверьте направление, диапазон угла, базу радиуса и размер сечения.");

    internal static GeometryFault Basis(string key) =>
        new("BC-004", key, "Неоднозначная или неподдерживаемая схема ввода.",
            "Выберите один предусмотренный набор размеров и одну базу для каждого радиуса.");

    internal static GeometryFault Gap(string key) =>
        new("BC-005", key, "После скругления нет места для прямого участка.",
            "Увеличьте исходный размер или уменьшите отступы до касаний.");

    internal static GeometryFault Join(string key) =>
        new("BC-006", key, "Не обеспечена непрерывность или касательность.",
            "Сверьте координаты стыка, направления и точность представления геометрии.");

    internal static GeometryFault AxisConflict(string key) =>
        new("BC-007", key, "Пересечение или наложение осевой траектории.",
            "Проверьте порядок, длину и направление звеньев; задайте замкнутость явно.");

    internal static GeometryFault MaterialConflict(string key) =>
        new("BC-008", key, "Границы материала пересекаются, касаются или вырождены.",
            "Проверьте радиус, зазор, размер и ориентацию сечения.");

    internal static double Positive(double value, string key) =>
        double.IsFinite(value) && value > 0 ? value : throw Size(key);

    internal static double SectionWidth(Section? s)
    {
        if (s is null) throw Missing("section");
        double width = Positive(s.Size, "section.size");
        if (s.Kind == SectionKind.Round)
        {
            if (s.Height is not null || s.OrientationRadians is not null) throw Basis("section");
            return Positive(width / 2, "section.diameter");
        }

        if (s.OrientationRadians is not double gamma || !double.IsFinite(gamma))
            throw Basis("section.orientation");
        if (s.Kind == SectionKind.Rectangle)
        {
            double height = Positive(s.Height ?? throw Missing("section.height"), "section.height");
            var (sin, cos) = Math.SinCos(gamma);
            return Positive(width / 2 * Math.Abs(cos) + height / 2 * Math.Abs(sin), "section.projection");
        }
        if (s.Kind != SectionKind.Hexagon || s.Height is not null) throw Basis("section.kind");
        // A flat normal is 30 degrees from either adjacent vertex; project the nearest vertex.
        double faceAngle = Math.Abs(Math.IEEERemainder(Plane.Heading(gamma), Math.PI / 3));
        return Positive(width / Math.Sqrt(3) * Math.Cos(Math.PI / 6 - faceAngle), "section.projection");
    }

    internal static double AxisRadius(double value, RadiusBasis basis, double h, string target)
    {
        if (!double.IsFinite(value) || value < 0) throw Angle(target);
        double radius = basis switch
        {
            RadiusBasis.Axis => value,
            RadiusBasis.Inner => value + h,
            RadiusBasis.Outer => value - h,
            _ => throw Basis(target)
        };
        if (!double.IsFinite(radius) || radius < h || radius <= 0) throw Angle(target);
        if (radius == h || !double.IsFinite(radius + h)) throw MaterialConflict(target);
        return radius;
    }
}

internal static class Plane
{
    internal const double HalfPi = Math.PI / 2;
    internal const double Degrees = Math.PI / 180;

    internal static double Dot(this Point2 a, Point2 b) => a.X * b.X + a.Y * b.Y;
    internal static double Cross(this Point2 a, Point2 b) => a.X * b.Y - a.Y * b.X;
    internal static double Norm(this Point2 v) => double.Hypot(v.X, v.Y);
    internal static Point2 Normal(this Point2 v) => new(-v.Y, v.X);
    internal static bool Finite(this Point2 v) => double.IsFinite(v.X) && double.IsFinite(v.Y);
    internal static double Heading(double radians)
    {
        // Sums of principal headings and one sweep need at most two turns of reduction.
        // Preserve exact quarter turns there. At large angles an approximate Tau multiplied
        // by the turn count loses the direction; use the trig library's range reduction.
        if (Math.Abs(radians) <= 2 * Math.Tau) return Math.IEEERemainder(radians, Math.Tau);
        if (!double.IsFinite(radians)) return double.NaN;
        var (sin, cos) = Math.SinCos(radians);
        return Math.Atan2(sin, cos);
    }

    internal static Point2 Unit(double heading)
    {
        // Exact quarter turns avoid manufacturing tiny steps at a nominally vertical flat end.
        double angle = Heading(heading);
        if (angle == 0) return new(1, 0);
        if (angle == HalfPi) return new(0, 1);
        if (angle == -HalfPi) return new(0, -1);
        if (Math.Abs(angle) == Math.PI) return new(-1, 0);
        var (sin, cos) = Math.SinCos(angle);
        return new(cos, sin);
    }

    internal static bool OnSweep(Segment arc, Point2 radial, double tolerance)
    {
        if (Math.Abs(arc.SweepRadians) == Math.Tau) return true;
        var startRadial = Unit(arc.StartHeadingRadians).Normal() * -Math.Sign(arc.SweepRadians);
        double relative = Math.Atan2(startRadial.Cross(radial), startRadial.Dot(radial))
                        * Math.Sign(arc.SweepRadians);
        if (relative < -tolerance) relative += Math.Tau;
        return relative <= Math.Abs(arc.SweepRadians) + tolerance;
    }
}
