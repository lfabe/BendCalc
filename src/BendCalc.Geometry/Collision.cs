using static BendCalc.Geometry.GeometryRules;
using static BendCalc.Geometry.Plane;

namespace BendCalc.Geometry;

/// <summary>
/// Pairwise analytic narrow phase after exact arc/line bounding boxes. A shared vertex is
/// permitted only at a prescribed join; an overlap is not a join, even for neighbours.
/// </summary>
internal static class Collision
{
    internal static Bounds2 Validate(Segment[] path, bool closed, bool material, Tolerances t)
    {
        var boxes = Array.ConvertAll(path, Primitives.Bounds);
        var result = boxes[0];
        for (int i = 0; i < path.Length; ++i)
        {
            result = Primitives.Union(result, boxes[i]);
            for (int j = i + 1; j < path.Length; ++j)
            {
                if (Separated(boxes[i], boxes[j], t.PositionMm)) continue;
                Point2? joint = j == i + 1 ? path[i].End : null;
                Point2? seam = closed && i == 0 && j == path.Length - 1 ? path[i].Start : null;
                if (!new Pair(path[i], path[j], t, joint, seam).Intersects()) continue;
                string target = path[i].Id + "/" + path[j].Id;
                throw material ? MaterialConflict(target) : AxisConflict(target);
            }
        }
        return result;
    }

    internal static void Between(Segment[] a, Segment[] b, Tolerances t)
    {
        var boxes = Array.ConvertAll(b, Primitives.Bounds);
        foreach (var item in a)
        {
            var box = Primitives.Bounds(item);
            for (int j = 0; j < b.Length; ++j)
                if (!Separated(box, boxes[j], t.PositionMm) && new Pair(item, b[j], t, null, null).Intersects())
                    throw MaterialConflict(item.Id + "/" + b[j].Id);
        }
    }

    private static bool Separated(Bounds2 a, Bounds2 b, double eps) =>
        a.MinX - b.MaxX > eps || b.MinX - a.MaxX > eps || a.MinY - b.MaxY > eps || b.MinY - a.MaxY > eps;

    private readonly struct Pair(Segment a, Segment b, Tolerances t, Point2? joint, Point2? seam)
    {
        private double Eps => t.PositionMm;

        internal bool Intersects()
        {
            if (a.IsArc && b.IsArc) return Circles();
            if (a.IsArc) return LineCircle(b, a);
            return b.IsArc ? LineCircle(a, b) : Lines();
        }

        private bool Forbidden(Point2 point)
        {
            if (!point.Finite()) throw Join(a.Id + "/" + b.Id);
            return !(joint is Point2 p && (point - p).Norm() <= Eps) &&
                   !(seam is Point2 q && (point - q).Norm() <= Eps);
        }

        private bool InRange(double position, double length) =>
            position >= -Eps && position <= length + Eps;

        private bool Lines()
        {
            var u = Unit(a.StartHeadingRadians);
            var v = Unit(b.StartHeadingRadians);
            var delta = b.Start - a.Start;
            double det = u.Cross(v);
            if (Math.Abs(det) * Math.Max(a.Length, b.Length) > Eps)
            {
                double x = delta.Cross(v) / det;
                double y = delta.Cross(u) / det;
                return InRange(x, a.Length) && InRange(y, b.Length) && Forbidden(a.Start + u * x);
            }

            if (Math.Abs(delta.Cross(u)) > Eps && Math.Abs((b.End - a.Start).Cross(u)) > Eps)
                return false;
            double p = delta.Dot(u), q = (b.End - a.Start).Dot(u);
            double lo = Math.Max(0, Math.Min(p, q)), hi = Math.Min(a.Length, Math.Max(p, q));
            return hi >= lo - Eps && (hi - lo > Eps || Forbidden(a.Start + u * lo));
        }

        private bool OnArc(Segment arc, Point2 point)
        {
            var direction = point - arc.Center!.Value;
            double tolerance = Math.Min(t.AngleRadians, Eps / arc.Radius!.Value);
            return OnSweep(arc, direction, tolerance)
                || (point - arc.Start).Norm() <= Eps || (point - arc.End).Norm() <= Eps;
        }

        private bool LineCircle(Segment line, Segment arc)
        {
            var u = Unit(line.StartHeadingRadians);
            var delta = arc.Center!.Value - line.Start;
            double r = arc.Radius!.Value, normal = Math.Abs(delta.Cross(u));
            if (normal - r > Eps) return false;
            double foot = delta.Dot(u);
            double span = Math.Sqrt(Math.Max(0, r - normal)) * Math.Sqrt(r + normal);
            if (!double.IsFinite(span)) throw Join(arc.Id);
            if (Math.Abs(r - normal) <= Eps && (joint.HasValue || seam.HasValue))
                span = 0; // A prescribed tangent point is a double root.
            return LineHit(line, arc, u, foot - span) || LineHit(line, arc, u, foot + span);
        }

        private bool LineHit(Segment line, Segment arc, Point2 u, double distance)
        {
            if (!InRange(distance, line.Length)) return false;
            var point = line.Start + u * distance;
            return OnArc(arc, point) && Forbidden(point);
        }

        private bool Circles()
        {
            var c = a.Center!.Value;
            var delta = b.Center!.Value - c;
            double d = delta.Norm(), r = a.Radius!.Value, s = b.Radius!.Value;
            if (!double.IsFinite(d) || !double.IsFinite(r + s)) throw Join(a.Id + "/" + b.Id);
            if (d > r + s + Eps || d < Math.Abs(r - s) - Eps) return false;
            if (d <= Eps)
            {
                if (Math.Abs(r - s) > Eps) return false;
                // Co-circular: endpoints catch every partial overlap. A midpoint distinguishes
                // identical intervals from complementary arcs sharing the same two endpoints.
                return Coincident(a, b) || Coincident(b, a);
            }

            // For two distinct tangent circles the common point is unique. At an exact
            // constructed join it is given, not an unknown: normalising a tiny centre
            // difference would amplify translation roundoff by roughly radius / d.
            // Keep the general intersection test for merely approximate closure.
            bool exactJoin = joint.HasValue && a.End == b.Start &&
                Heading(a.EndHeadingRadians - b.StartHeadingRadians) == 0;
            bool exactSeam = seam.HasValue && a.Start == b.End &&
                Heading(a.StartHeadingRadians - b.EndHeadingRadians) == 0;
            if (exactJoin || exactSeam)
            {
                if (r == s && Math.Sign(a.SweepRadians) == Math.Sign(b.SweepRadians))
                    return Coincident(a, b) || Coincident(b, a);
                return false;
            }

            var u = delta * (1 / d);
            double along = d / 2 + ((r - s) / d) * ((r + s) / 2);
            var foot = c + u * along;
            double height = Math.Sqrt(Math.Max(0, r - Math.Abs(along))) * Math.Sqrt(r + Math.Abs(along));
            if (!double.IsFinite(height) || !foot.Finite()) throw Join(a.Id + "/" + b.Id);
            if ((joint.HasValue || seam.HasValue) &&
                (Math.Abs(d - (r + s)) <= Eps || Math.Abs(d - Math.Abs(r - s)) <= Eps))
                height = 0;
            var offset = u.Normal() * height;
            return Common(foot + offset) || Common(foot - offset);
        }

        private bool Common(Point2 p) => OnArc(a, p) && OnArc(b, p) && Forbidden(p);

        private bool Coincident(Segment first, Segment second)
        {
            var half = Unit(first.StartHeadingRadians + first.SweepRadians / 2).Normal();
            var middle = first.Center!.Value - half * (Math.Sign(first.SweepRadians) * first.Radius!.Value);
            return (OnArc(second, first.Start) && Forbidden(first.Start)) ||
                   (OnArc(second, first.End) && Forbidden(first.End)) ||
                   (OnArc(second, middle) && Forbidden(middle));
        }
    }
}
