using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;
using DraftDrawing = BendCalc.Desktop.Presentation.Drawing;

namespace BendCalc.Desktop;

/// <summary>A projection of validated kernel geometry. The viewport has no reference to the builder.</summary>
public sealed class Sketch : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;
    public static readonly DependencyProperty DrawingProperty = DependencyProperty.Register(nameof(Drawing), typeof(DraftDrawing),
        typeof(Sketch), new FrameworkPropertyMetadata(null, Render, OnDrawingChanged));
    private static DependencyProperty Toggle(string name, bool initial) => DependencyProperty.Register(name, typeof(bool),
        typeof(Sketch), new FrameworkPropertyMetadata(initial, Render));
    public static readonly DependencyProperty ShowAxisProperty = Toggle(nameof(ShowAxis), true);
    public static readonly DependencyProperty ShowBoundaryProperty = Toggle(nameof(ShowBoundary), true);
    public static readonly DependencyProperty ShowTangenciesProperty = Toggle(nameof(ShowTangencies), true);
    public static readonly DependencyProperty ShowVerticesProperty = Toggle(nameof(ShowVertices), false);
    public static readonly DependencyProperty ShowDimensionsProperty = Toggle(nameof(ShowDimensions), true);
    public DraftDrawing? Drawing { get => (DraftDrawing?)GetValue(DrawingProperty); set => SetValue(DrawingProperty, value); }
    public bool ShowAxis { get => (bool)GetValue(ShowAxisProperty); set => SetValue(ShowAxisProperty, value); }
    public bool ShowBoundary { get => (bool)GetValue(ShowBoundaryProperty); set => SetValue(ShowBoundaryProperty, value); }
    public bool ShowTangencies { get => (bool)GetValue(ShowTangenciesProperty); set => SetValue(ShowTangenciesProperty, value); }
    public bool ShowVertices { get => (bool)GetValue(ShowVerticesProperty); set => SetValue(ShowVerticesProperty, value); }
    public bool ShowDimensions { get => (bool)GetValue(ShowDimensionsProperty); set => SetValue(ShowDimensionsProperty, value); }

    private readonly List<(Rect Rect, Field Field)> labels = [];
    private readonly HashSet<string> highlighted = new(StringComparer.Ordinal);
    private string? sizeKey;
    private Point? dragStart;
    private Vector offset;
    private double zoom = 1;
    private double scale;
    private Point centre;
    private Point2 middle;
    private static readonly Brush Ink = Colour(23, 53, 76);
    private static readonly Brush Teal = Colour(2, 108, 109);
    private static readonly Brush Surface = Colour(248, 251, 253);
    private static readonly Brush Metal = Colour(192, 225, 231);
    private static readonly Brush Orange = Colour(182, 73, 7);
    private static readonly Brush Guide = Colour(111, 138, 154);
    private static readonly Pen Border = Stroke(Ink, 1.6);
    private static readonly Pen CentreLine = Stroke(Teal, 1.4, new DashStyle([8, 3, 1.5, 3], 0));
    private static readonly Pen Extension = Stroke(Guide, 1, DashStyles.Dash);
    private static readonly Pen Leader = Stroke(Guide, 1);
    private static readonly Pen Accent = Stroke(Orange, 3);
    private static readonly Pen Excluded = Stroke(Orange, 1.8, DashStyles.Dot);
    public int VisibleDimensions => labels.Count;
    public event Action<Field, bool>? EditRequested;
    public Sketch()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;
    }

    private static void OnDrawingChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var view = (Sketch)sender;
        view.labels.Clear();
        var old = (args.OldValue as DraftDrawing)?.Model;
        var current = (args.NewValue as DraftDrawing)?.Model;
        if (current is null || old?.TemplateId != current.TemplateId)
        {
            view.Highlight(null);
            view.Fit();
        }
    }

    private static Brush Colour(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen Stroke(Brush colour, double width, DashStyle? dash = null)
    {
        var pen = new Pen(colour, width) { DashStyle = dash ?? DashStyles.Solid };
        pen.Freeze();
        return pen;
    }

    public void Highlight(Field? field)
    {
        sizeKey = field?.Key;
        highlighted.Clear();
        if (field is not null && Drawing?.Dimensions.FirstOrDefault(d => d.Input == field) is { } dimension)
            highlighted.UnionWith(dimension.Ids);
        InvalidateVisual();
    }

    public void SelectTerm(string id)
    {
        sizeKey = null;
        highlighted.Clear();
        highlighted.Add(id);
        InvalidateVisual();
    }

    public void Fit() { zoom = 1; offset = default; InvalidateVisual(); }
    public void Pan(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return;
        offset = new(Math.Clamp(offset.X + x, -1e6, 1e6), Math.Clamp(offset.Y + y, -1e6, 1e6));
        InvalidateVisual();
    }
    public void Zoom(double factor) => ZoomAt(factor, new(ActualWidth / 2, ActualHeight / 2));
    private void ZoomAt(double factor, Point target)
    {
        if (!double.IsFinite(factor) || factor <= 0) return;
        var next = Math.Clamp(zoom * factor, .1, 50);
        var pointer = target - new Point(ActualWidth / 2, ActualHeight / 2);
        offset = pointer + (offset - pointer) * (next / zoom);
        zoom = next;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomAt(e.Delta > 0 ? 1.2 : 1 / 1.2, e.GetPosition(this));
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        var hit = labels.FirstOrDefault(x => x.Rect.Contains(p)).Field;
        if (hit != null)
        {
            Highlight(hit);
            EditRequested?.Invoke(hit, e.ClickCount > 1);
        }
        else
        {
            Focus();
            if (e.ClickCount > 1) Fit();
            else { dragStart = p; CaptureMouse(); }
        }
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (IsMouseCaptured && dragStart is Point start)
        {
            Pan(p.X - start.X, p.Y - start.Y);
            dragStart = p;
        }
        else Cursor = labels.Any(x => x.Rect.Contains(p)) ? Cursors.IBeam : Cursors.Hand;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        dragStart = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { dragStart = null; base.OnLostMouseCapture(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Add or Key.OemPlus: Zoom(1.2); break;
            case Key.Subtract or Key.OemMinus: Zoom(1 / 1.2); break;
            case Key.Left: Pan(-25, 0); break;
            case Key.Right: Pan(25, 0); break;
            case Key.Up: Pan(0, -25); break;
            case Key.Down: Pan(0, 25); break;
            case Key.Home: Fit(); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var area = new Rect(RenderSize);
        labels.Clear();
        dc.DrawRectangle(Surface, null, area);
        if (ActualWidth < 8 || ActualHeight < 8 || Drawing?.Model is not { } model) return;
        var bounds = model.MaterialBounds;
        var margins = ShowDimensions ? 138 : 28;
        scale = Math.Min(Math.Max(10, ActualWidth - margins) / bounds.Width,
            Math.Max(10, ActualHeight - margins) / bounds.Height) * zoom;
        if (!(scale > 0 && double.IsFinite(scale))) return;
        middle = new(bounds.MinX + bounds.Width / 2, bounds.MinY + bounds.Height / 2);
        centre = new Point(ActualWidth / 2, ActualHeight / 2) + offset;

        for (double x = 12; x < ActualWidth; x += 24)
            for (double y = 12; y < ActualHeight; y += 24)
                dc.DrawEllipse(Brushes.LightSteelBlue, null, new(x, y), .64, .64);

        if (ShowBoundary) DrawMaterial(dc, model);
        for (int i = 0; i < model.Segments.Count; ++i)
        {
            var seg = model.Segments[i];
            if (ShowAxis) DrawSegment(dc, seg, seg.Included ? CentreLine : Excluded);
            if (highlighted.Contains(seg.Id)) DrawSegment(dc, HighlightPath(model, i), Accent);
            if (ShowVertices && TemplateProjector.VirtualVertex(seg) is Point2 cross)
            {
                var p = Map(cross);
                if (Math.Abs(p.X) < 1e6 && Math.Abs(p.Y) < 1e6)
                {
                    dc.DrawLine(Extension, Map(seg.Start), p);
                    dc.DrawLine(Extension, Map(seg.End), p);
                    dc.DrawRectangle(Brushes.White, Leader, new Rect(p.X - 3, p.Y - 3, 6, 6));
                }
            }
            if (ShowTangencies && seg.IsArc)
            {
                dc.DrawEllipse(Brushes.White, Border, Map(seg.Start), 3.2, 3.2);
                dc.DrawEllipse(Brushes.White, Border, Map(seg.End), 3.2, 3.2);
                var c = Map(seg.Center!.Value);
                dc.DrawLine(Leader, c - new Vector(3.5, 0), c + new Vector(3.5, 0));
                dc.DrawLine(Leader, c - new Vector(0, 3.5), c + new Vector(0, 3.5));
            }
        }
        if (ShowAxis)
        {
            var s = model.Segments[0];
            var origin = Map(s.Start);
            var forward = new Vector(Math.Cos(s.StartHeadingRadians), -Math.Sin(s.StartHeadingRadians));
            var normal = new Vector(-forward.Y, forward.X);
            dc.DrawLine(Border, origin - forward * 8 + normal * 4, origin);
            dc.DrawLine(Border, origin - forward * 8 - normal * 4, origin);
        }
        if (ShowDimensions) DrawLabels(dc, model, Drawing.Dimensions);
    }

    private Segment HighlightPath(GeometryModel model, int i)
    {
        var seg = model.Segments[i];
        if (sizeKey is null || !seg.IsArc) return seg;
        var inner = sizeKey.StartsWith("Rin", StringComparison.Ordinal);
        var outer = sizeKey.StartsWith("Rout", StringComparison.Ordinal);
        if (!inner && !outer) return seg;
        return inner == (seg.SweepRadians > 0) ? model.LeftBoundary[i] : model.RightBoundary[i];
    }

    private Point Map(Point2 world) => new(centre.X + (world.X - middle.X) * scale, centre.Y - (world.Y - middle.Y) * scale);

    // Two independent boundary loops for a closed axis; flat end caps only for an open chain.
    private void DrawMaterial(DrawingContext dc, GeometryModel model)
    {
        var region = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var path = region.Open())
        {
            path.BeginFigure(Map(model.LeftBoundary[0].Start), true, true);
            foreach (var s in model.LeftBoundary) Append(path, s);
            if (model.Closed) path.BeginFigure(Map(model.RightBoundary[^1].End), true, true);
            else Append(path, model.EndCaps[1]);
            for (int i = model.RightBoundary.Count - 1; i >= 0; i--) Append(path, model.RightBoundary[i], true);
            if (!model.Closed) Append(path, model.EndCaps[0]);
        }
        dc.DrawGeometry(Metal, Border, region);
    }

    private void DrawSegment(DrawingContext dc, Segment segment, Pen pen)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(Map(segment.Start), false, false);
            Append(path, segment);
        }
        dc.DrawGeometry(null, pen, geometry);
    }

    private void Append(StreamGeometryContext path, Segment s, bool reverse = false)
    {
        Point end = Map(reverse ? s.Start : s.End);
        if (!s.IsArc) { path.LineTo(end, true, false); return; }
        var q = reverse ? -s.SweepRadians : s.SweepRadians;
        var direction = q > 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
        var pixels = s.Radius!.Value * scale;
        if (pixels > 1e8 || !double.IsFinite(pixels))
        {
            // A tiny-angle bend whose centre is outside renderer precision; visual chord only.
            path.LineTo(end, true, false);
            return;
        }
        var radius = new Size(pixels, pixels);
        if (Math.Abs(q) == Math.Tau)
        {
            var start = Map(reverse ? s.End : s.Start);
            var c = Map(s.Center!.Value);
            path.ArcTo(c + (c - start), radius, 0, false, direction, true, false);
            path.ArcTo(end, radius, 0, false, direction, true, false);
        }
        else path.ArcTo(end, radius, 0, Math.Abs(q) > Math.PI, direction, true, false);
    }

    private Point Anchor(Segment s)
    {
        var p = Map(s.Start);
        if (!s.IsArc) return p + (Map(s.End) - p) * .5;
        var c = Map(s.Center!.Value);
        var v = p - c;
        var (sin, cos) = Math.SinCos(-s.SweepRadians / 2);
        return c + new Vector(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }

    private void DrawLabels(DrawingContext dc, GeometryModel model, IReadOnlyList<Dimension> dimensions)
    {
        var byId = model.Segments.ToDictionary(s => s.Id, StringComparer.Ordinal);
        // Large DXF chains retain every dimension in the editor. Give the focused field first
        // choice on the sketch; don't attempt thousands of overlapping labels in a tiny view.
        var capacity = Math.Clamp((int)(ActualWidth * ActualHeight / 4300), 6, 96);
        foreach (var dimension in dimensions.OrderByDescending(x => x.Input.Key == sizeKey))
        {
            if (labels.Count >= capacity) break;
            var f = dimension.Input;
            var candidate = dimension.Ids.FirstOrDefault(id => byId.TryGetValue(id, out var s) && !s.IsArc);
            if (f.Key is "W" or "Wax" or "Win") candidate = "S2";
            if (candidate == null) candidate = dimension.Ids.FirstOrDefault();
            if (candidate == null || !byId.TryGetValue(candidate, out var linked)) continue;
            var anchor = Anchor(linked);
            if (!double.IsFinite(anchor.X) || !double.IsFinite(anchor.Y) ||
                anchor.X < -15 || anchor.Y < -15 || anchor.X > ActualWidth + 15 || anchor.Y > ActualHeight + 15) continue;
            string name = f.Key.Replace("alpha", "α").Replace("beta", "β").Replace("phi", "φ").Replace(".sweep", " θ");
            string value = Numbers.Parse(f.Text) is double number ? Numbers.Display(number) : f.Text;
            bool active = f.Key == sizeKey;
            var text = new FormattedText($"{name}  {value}{(f.Unit == "°" ? "°" : "")}", CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                    FontWeights.SemiBold, FontStretches.Normal), 12.5, active ? Brushes.White : Ink,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var w = text.Width + 15;
            var h = text.Height + 8;
            if (w + 8 >= ActualWidth || h + 8 >= ActualHeight) continue;
            var angle = Math.Atan2(anchor.Y - centre.Y, anchor.X - centre.X);
            Rect best = Rect.Empty;
            foreach (var distance in new[] { 38, 64, 92, 120, 154 })
            {
                foreach (double delta in new[] { 0, .72, -.72, 1.3, -1.3, 2.1, -2.1, Math.PI })
                {
                    double x = anchor.X + Math.Cos(angle + delta) * (distance + w * .32);
                    double y = anchor.Y + Math.Sin(angle + delta) * distance;
                    var r = new Rect(Math.Clamp(x - w / 2, 4, ActualWidth - w - 4),
                        Math.Clamp(y - h / 2, 4, ActualHeight - h - 4), w, h);
                    if (r.Contains(anchor) || labels.Any(l => Rect.Inflate(l.Rect, 3, 3).IntersectsWith(r))) continue;
                    best = r;
                    break;
                }
                if (!best.IsEmpty) break;
            }
            if (best.IsEmpty) continue;
            labels.Add((best, f));
            var tip = new Point(Math.Clamp(anchor.X, best.Left, best.Right), Math.Clamp(anchor.Y, best.Top, best.Bottom));
            dc.DrawLine(Leader, anchor, tip);
            dc.DrawEllipse(active ? Orange : Teal, null, anchor, 2.6, 2.6);
            dc.DrawRoundedRectangle(active ? Orange : Brushes.White, active ? null : Leader, best, 5, 5);
            dc.DrawText(text, best.TopLeft + new Vector(7.5, 4));
        }
    }
}
