using System.Collections.Immutable;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Presentation;

/// <summary>Coordinates for drawing only. No plotted point is an input to a calculation.</summary>
public readonly record struct ViewPoint(double X, double Y, double Z);
public sealed record CurveStroke(string Id, ImmutableArray<ViewPoint> Points);
public sealed record ProjectionStroke(string Id, IReadOnlyList<Point2> Points);
public sealed record ProjectedCurve(double MinX, double MinY, double MaxX, double MaxY, IReadOnlyList<ProjectionStroke> Strokes);

public sealed record CurveScene(IReadOnlyList<CurveStroke> Strokes, bool Planar, string Caption)
{
    public const double DefaultAzimuth = Math.PI / 4;
    public static readonly double DefaultElevation = Math.Asin(1 / Math.Sqrt(3));
    public static Point2 Vector(ViewPoint p, double azimuth, double elevation)
    {
        var (s, c) = Math.SinCos(azimuth);
        var (v, w) = Math.SinCos(elevation);
        return new(p.X * c - p.Y * s, (p.X * s + p.Y * c) * v + p.Z * w);
    }

    internal static Bounds2 ArcEnvelope(Point2 start, Point2 end, Point2 center, double radius, double sweep)
    {
        double minX = Math.Min(start.X, end.X), minY = Math.Min(start.Y, end.Y);
        double maxX = Math.Max(start.X, end.X), maxY = Math.Max(start.Y, end.Y);
        double heading = Math.Atan2(start.Y - center.Y, start.X - center.X);
        for (int i = 0; i < 4; i++)
        {
            double a = i * Math.PI / 2;
            double delta = ((a - heading) * Math.Sign(sweep) + Math.Tau) % Math.Tau;
            if (delta > Math.Abs(sweep)) continue;
            var p = center + new Point2(double.CosPi(i * .5), double.SinPi(i * .5)) * radius;
            minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
        }
        return new(minX, minY, maxX, maxY);
    }

    public ProjectedCurve Project(double azimuth, double elevation)
    {
        var (s, c) = Math.SinCos(azimuth);
        var (v, w) = Math.SinCos(elevation);
        double left = double.PositiveInfinity, bottom = left, right = double.NegativeInfinity, top = right;
        var paths = new List<ProjectionStroke>();
        foreach (var stroke in Strokes)
        {
            var points = new Point2[stroke.Points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                var p = stroke.Points[i];
                var q = new Point2(p.X * c - p.Y * s, (p.X * s + p.Y * c) * v + p.Z * w);
                points[i] = q;
                left = Math.Min(left, q.X); right = Math.Max(right, q.X);
                bottom = Math.Min(bottom, q.Y); top = Math.Max(top, q.Y);
            }
            paths.Add(new(stroke.Id, points));
        }
        return new(left, bottom, right, top, paths);
    }

    internal ReportSketch? Illustration(string note)
    {
        var view = Project(Planar ? 0 : DefaultAzimuth, Planar ? Math.PI / 2 : DefaultElevation);
        const int maximum = 20_000;
        if (view.Strokes.Count is 0 or >= maximum ||
            new[] { view.MinX, view.MinY, view.MaxX, view.MaxY }.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1e12) ||
            Math.Max(view.MaxX - view.MinX, view.MaxY - view.MinY) < 1e-9) return null;

        // Long windings have up to 196609 visual points. Stay within both renderers' safety
        // cap without changing any stored length, measurement, end point or integration budget.
        int stride = Math.Max(1, (int)Math.Ceiling((double)view.Strokes.Sum(x => x.Points.Count - 1)
            / (maximum - view.Strokes.Count)));
        List<ReportSegment> lines = [];
        foreach (var path in view.Strokes)
        {
            for (int i = 0; i + 1 < path.Points.Count; i += stride)
            {
                var a = path.Points[i]; var b = path.Points[Math.Min(i + stride, path.Points.Count - 1)];
                if (a == b) continue;
                lines.Add(ReportSegment.Line(a.X, a.Y, b.X, b.Y));
            }
        }
        if (lines.Count == 0) return null;
        return new(view.MinX, view.MinY, view.MaxX, view.MaxY, lines)
        {
            ProjectionNote = note + (stride == 1 ? "" : $" Для печати взята каждая {stride}-я точка и концы участков.")
        };
    }
}
