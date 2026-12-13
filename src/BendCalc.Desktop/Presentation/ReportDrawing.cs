using BendCalc.Geometry;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Presentation;

/// <summary>Only view geometry is added here. Every reported measurement comes from GeometryModel.</summary>
internal static class ReportDrawing
{
    public static ReportSketch Create(GeometryModel model)
    {
        List<ReportSegment> lines = [];
        List<ReportMarker> labels = [];
        void Add(Segment s, ReportSegmentRole role)
        {
            string title = role == ReportSegmentRole.Axis ? $"{s.Id} {s.Label}".Trim() : "";
            lines.Add(new(s.Start.X, s.Start.Y, s.End.X, s.End.Y, s.Radius,
                s.Center?.X, s.Center?.Y, s.SweepRadians, title) { Role = role });
        }
        foreach (var line in model.LeftBoundary) Add(line, ReportSegmentRole.Boundary);
        foreach (var line in model.RightBoundary) Add(line, ReportSegmentRole.Boundary);
        foreach (var line in model.EndCaps) Add(line, ReportSegmentRole.Boundary);
        foreach (var line in model.Segments) Add(line, ReportSegmentRole.Axis);

        var b = model.MaterialBounds;
        double span = Math.Max(Math.Max(b.Width, b.Height), 3);
        double pitch = span / 17;
        // Labels have their own outer margins; they must not replace physical extents in the calculation.
        double x = b.MaxX + 1.6 * pitch, y = b.MinY - 1.6 * pitch;
        double minX = Math.Min(b.MinX - .7 * pitch, b.MinX + b.Width / 2 - 5.5 * pitch);
        double minY = y - 1.8 * pitch, maxX = x + 10 * pitch, maxY = b.MaxY + pitch;
        void Dimension(double x1, double y1, double x2, double y2)
        {
            if (x1 == x2 && y1 == y2) return;
            lines.Add(ReportSegment.Line(x1, y1, x2, y2)
                with { Role = ReportSegmentRole.Dimension });
        }
        // Witness lines and separate arrowheads. Short spans use arrows outside the limits.
        Dimension(b.MinX, b.MinY - .18 * pitch, b.MinX, y - .35 * pitch);
        Dimension(b.MaxX, b.MinY - .18 * pitch, b.MaxX, y - .35 * pitch);
        Dimension(b.MaxX + .18 * pitch, b.MaxY, x + .35 * pitch, b.MaxY);
        Dimension(b.MaxX + .18 * pitch, b.MinY, x + .35 * pitch, b.MinY);
        double dx = b.Width < 2 * pitch ? -1 : 1;
        double dy = b.Height < 2 * pitch ? -1 : 1;
        double arrow = .43 * pitch, wing = .14 * pitch;
        Dimension(b.MinX + Math.Min(0, dx) * pitch, y, b.MaxX - Math.Min(0, dx) * pitch, y);
        Dimension(x, b.MinY + Math.Min(0, dy) * pitch, x, b.MaxY - Math.Min(0, dy) * pitch);
        foreach (var sign in new[] { -1, 1 })
        {
            Dimension(b.MinX, y, b.MinX + dx * arrow, y + sign * wing);
            Dimension(b.MaxX, y, b.MaxX - dx * arrow, y + sign * wing);
            Dimension(x, b.MinY, x + sign * wing, b.MinY + dy * arrow);
            Dimension(x, b.MaxY, x + sign * wing, b.MaxY - dy * arrow);
        }
        string wide = $"X {Numbers.Display(b.Width, 3)} мм";
        string high = $"Y {Numbers.Display(b.Height, 3)} мм";
        labels.Add(new(b.MinX + b.Width / 2 - .25 * wide.Length * pitch, y - 1.25 * pitch, wide));
        labels.Add(new(x + .6 * pitch, b.MinY + b.Height / 2 - .3 * pitch, high));
        foreach (var line in lines)
        {
            minX = Math.Min(minX, Math.Min(line.StartX, line.EndX));
            minY = Math.Min(minY, Math.Min(line.StartY, line.EndY));
            maxX = Math.Max(maxX, Math.Max(line.StartX, line.EndX));
            maxY = Math.Max(maxY, Math.Max(line.StartY, line.EndY));
        }
        return new(minX, minY, maxX, maxY, lines) { Markers = labels };
    }
}
