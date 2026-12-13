using static BendCalc.Geometry.GeometryRules;
using static BendCalc.Geometry.Plane;

namespace BendCalc.Geometry;

internal static class Primitives
{
    internal static Segment Line(Straight input, Point2 start, double heading, Tolerances t)
    {
        if (Positive(input.Length, input.Id) <= t.PositionMm) throw Size(input.Id);
        var end = start + Unit(heading) * input.Length;
        CheckLength(start, end, input.Length, t, input.Id);
        return new(input.Id, start, end, heading, heading, input.Length, null, null, 0, input.Label, input.Included);
    }

    internal static Segment Bend(Arc input, Point2 start, double heading, double h, bool mirror,
        bool ring, Tolerances t)
    {
        double r = AxisRadius(input.Radius, input.Basis, h, input.Id);
        double q = mirror ? -input.SweepRadians : input.SweepRadians;
        double magnitude = Math.Abs(q);
        if (!double.IsFinite(q) || magnitude <= t.AngleRadians ||
            (magnitude >= Math.Tau - t.AngleRadians && !(ring && magnitude == Math.Tau)))
            throw Angle(input.Id);
        // Proximity of the endpoints cannot distinguish a tiny arc from a full turn.
        if (ring && magnitude != Math.Tau) throw Join(input.Id);
        if (r - h <= t.PositionMm) throw MaterialConflict(input.Id);
        int side = Math.Sign(q);
        var tangent = Unit(heading);
        var normal = tangent.Normal();
        var center = start + normal * (side * r);
        var turn = Unit(magnitude);
        // Integrate tangent components directly. 2 sin²(q/2) avoids cancellation at shallow angles.
        double rise = magnitude < HalfPi ? 2 * Math.Pow(Math.Sin(magnitude / 2), 2) : 1 - turn.X;
        var end = start + tangent * (r * turn.Y) + normal * (side * r * rise);
        double length = Positive(r * magnitude, input.Id);
        CheckLength(start, center, r, t, input.Id);
        CheckLength(end, center, r, t, input.Id);
        if (!ring && (end - start).Norm() <= t.PositionMm) throw Angle(input.Id);
        return new(input.Id, start, end, heading, Heading(heading + q), length,
            center, r, q, input.Label, input.Included);
    }

    internal static Segment Reverse(Segment s) => s with
    {
        Start = s.End, End = s.Start,
        StartHeadingRadians = Heading(s.EndHeadingRadians + Math.PI),
        EndHeadingRadians = Heading(s.StartHeadingRadians + Math.PI),
        SweepRadians = -s.SweepRadians
    };

    internal static Segment Offset(Segment s, double signedWidth, Tolerances t)
    {
        var start = s.Start + Unit(s.StartHeadingRadians).Normal() * signedWidth;
        var end = s.End + Unit(s.EndHeadingRadians).Normal() * signedWidth;
        string id = (signedWidth > 0 ? "left/" : "right/") + s.Id;
        if (s.Center is not Point2 c)
        {
            CheckLength(start, end, s.Length, t, id);
            return s with { Id = id, Start = start, End = end };
        }
        double r = s.Radius!.Value - Math.Sign(s.SweepRadians) * signedWidth;
        if (!double.IsFinite(r) || r <= t.PositionMm) throw MaterialConflict(id);
        CheckLength(start, c, r, t, id);
        CheckLength(end, c, r, t, id);
        return s with
        {
            Id = id, Start = start, End = end,
            Radius = r, Length = Positive(r * Math.Abs(s.SweepRadians), id)
        };
    }

    internal static Segment Cap(string id, Point2 start, Point2 end, double direction, double width, Tolerances t)
    {
        CheckLength(start, end, width, t, id);
        return new("cap/" + id, start, end, Heading(direction), Heading(direction), width, null, null, 0);
    }

    private static void CheckLength(Point2 p, Point2 q, double expected, Tolerances t, string key)
    {
        if (!p.Finite() || !q.Finite()) throw Size(key);
        double measured = (p - q).Norm();
        if (!double.IsFinite(measured) || measured <= 0 || Math.Abs(measured - expected) > t.PositionMm)
            throw Join(key);
    }

    private static readonly Point2[] Cardinals = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    internal static Bounds2 Bounds(Segment s)
    {
        var b = new Bounds2(Math.Min(s.Start.X, s.End.X), Math.Min(s.Start.Y, s.End.Y),
            Math.Max(s.Start.X, s.End.X), Math.Max(s.Start.Y, s.End.Y));
        if (s.Center is Point2 c)
        {
            foreach (var radial in Cardinals)
            {
                if (!OnSweep(s, radial, 0)) continue;
                var extremum = c + radial * s.Radius!.Value;
                if (!extremum.Finite()) throw Size(s.Id);
                b = Union(b, new Bounds2(extremum.X, extremum.Y, extremum.X, extremum.Y));
            }
        }
        return b;
    }

    internal static Bounds2 Union(Bounds2 a, Bounds2 b)
    {
        var result = new Bounds2(Math.Min(a.MinX, b.MinX), Math.Min(a.MinY, b.MinY),
            Math.Max(a.MaxX, b.MaxX), Math.Max(a.MaxY, b.MaxY));
        if (!double.IsFinite(result.Width) || !double.IsFinite(result.Height)) throw Size("bounds");
        return result;
    }
}
