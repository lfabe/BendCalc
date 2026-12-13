using System.Windows;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;

namespace BendCalc.Desktop;

/// <summary>The selected source path, not a calculated axis. Arcs remain analytic in this preview.</summary>
public sealed class DxfTraceSketch : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(nameof(Rows),
        typeof(IReadOnlyList<DxfTraceRow>), typeof(DxfTraceSketch),
        new FrameworkPropertyMetadata(Array.Empty<DxfTraceRow>(), Render));
    public static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(nameof(Highlight),
        typeof(DxfTraceRow), typeof(DxfTraceSketch), new FrameworkPropertyMetadata(null, Render));
    public IReadOnlyList<DxfTraceRow> Rows
    {
        get => (IReadOnlyList<DxfTraceRow>?)GetValue(RowsProperty) ?? [];
        set => SetValue(RowsProperty, value);
    }
    public DxfTraceRow? Highlight { get => (DxfTraceRow?)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        if (Rows.Count == 0 || ActualWidth < 50 || ActualHeight < 50) return;

        // A visual-only envelope. Keep untrusted coordinates out of WPF until scaled to the viewport.
        double x0 = double.PositiveInfinity, y0 = x0, x1 = double.NegativeInfinity, y1 = x1;
        void Include(Point2 p)
        {
            x0 = Math.Min(p.X, x0); x1 = Math.Max(p.X, x1);
            y0 = Math.Min(p.Y, y0); y1 = Math.Max(p.Y, y1);
        }
        foreach (var row in Rows)
        {
            var s = row.Source;
            Include(s.StartMm); Include(s.EndMm);
            if (s.CenterMm is not Point2 center || s.RadiusMm is not double radius) continue;
            double start = Math.Atan2(s.StartMm.Y - center.Y, s.StartMm.X - center.X);
            for (int i = 0; i < 4; i++)
            {
                double a = i * Math.PI / 2;
                double delta = ((a - start) * Math.Sign(s.SweepRadians) + Math.Tau) % Math.Tau;
                if (delta <= Math.Abs(s.SweepRadians)) Include(center + new Point2(Math.Cos(a), Math.Sin(a)) * radius);
            }
        }
        var k = Math.Min((ActualWidth - 46) / (x1 - x0), (ActualHeight - 46) / (y1 - y0));
        if (!double.IsFinite(k) || k <= 0) return;
        var ox = (ActualWidth - (x1 - x0) * k) / 2;
        var oy = (ActualHeight - (y1 - y0) * k) / 2;
        Point Map(Point2 p) => new(ox + k * (p.X - x0), oy + k * (y1 - p.Y));

        foreach (var row in Rows)
        {
            var s = row.Source;
            var pen = row == Highlight ? new Pen(Brushes.Chocolate, 3.5) : new Pen(Brushes.DarkSlateGray, 2);
            var start = Map(s.StartMm); var end = Map(s.EndMm);
            if (s.RadiusMm is not double r) dc.DrawLine(pen, start, end);
            else if (Math.Abs(s.SweepRadians) >= Math.Tau && s.CenterMm is Point2 c)
                dc.DrawEllipse(null, pen, Map(c), r * k, r * k);
            else if (r * k is > 0 and < 1e10)
            {
                var path = new StreamGeometry();
                using (var part = path.Open())
                {
                    part.BeginFigure(start, false, false);
                    part.ArcTo(end, new Size(r * k, r * k), 0, Math.Abs(s.SweepRadians) > Math.PI,
                        s.SweepRadians > 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise,
                        true, false);
                }
                dc.DrawGeometry(null, pen, path);
            }
        }
        var first = Rows[0].Source;
        var p = Map(first.StartMm);
        var t = new Vector(Math.Cos(first.StartHeadingRadians), -Math.Sin(first.StartHeadingRadians));
        var n = new Vector(-t.Y, t.X);
        var pointer = new Pen(Brushes.Teal, 2.4);
        dc.DrawEllipse(Brushes.Teal, null, p, 4, 4);
        dc.DrawLine(pointer, p, p + t * 18);
        dc.DrawLine(pointer, p + t * 18, p + t * 11 + n * 5);
        dc.DrawLine(pointer, p + t * 18, p + t * 11 - n * 5);
    }
}
