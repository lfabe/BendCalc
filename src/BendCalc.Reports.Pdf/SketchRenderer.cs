using System.Globalization;
using BendCalc.Infrastructure.Export;
using PdfSharp.Drawing;

namespace BendCalc.Reports.Pdf;

/// <summary>All transforms below are for the printed sketch only. No sampled value enters a calculation.</summary>
internal sealed class SketchRenderer
{
    private readonly XGraphics _g;
    private readonly ReportText _text;
    private readonly ReportSketch _sketch;
    private readonly XRect _frame;
    private readonly double _scale;
    private double _left;
    private readonly double _top;
    private readonly bool[,] _occupied;
    private readonly bool[,] _lettering;
    private readonly bool _axesOnly;
    private readonly List<ReportItem> _legend = [];
    private readonly XPen _axis = new(Paper.Accent, 1.1) { DashPattern = [8, 2.3, 1.5, 2.3] };
    private readonly XPen _boundary = new(Paper.Ink, 1.4);
    private readonly XPen _dimension = new(Paper.Muted, .7);
    private readonly XPen _auxiliary = new(XColor.FromArgb(85, 102, 115), .7) { DashPattern = [3, 3] };

    private SketchRenderer(XGraphics g, ReportText text, ReportSketch sketch, XRect frame)
    {
        _g = g;
        _text = text;
        _sketch = sketch;
        _frame = frame;
        var width = sketch.MaxX - sketch.MinX;
        var height = sketch.MaxY - sketch.MinY;
        CheckRange(sketch.MinX, sketch.MinY);
        CheckRange(sketch.MaxX, sketch.MaxY);
        if (width < 0 || height < 0 || width == 0 && height == 0 ||
            sketch.Segments.Count is < 1 or > 20_000 || sketch.Markers.Count > 512)
            throw new ArgumentException("Недопустимые границы или число элементов эскиза.");
        _axesOnly = sketch.Segments.All(s => s.Role == ReportSegmentRole.Axis);
        // A complete scene already reserves margins for its supplied dimension lines and text.
        _scale = Math.Min((frame.Width - (_axesOnly ? 124 : 84)) / width,
            (frame.Height - (_axesOnly ? 68 : 28)) / height);
        if (!double.IsFinite(_scale)) throw new ArgumentException("Слишком малый размер эскиза.");
        _left = frame.X + (frame.Width - width * _scale) / 2;
        _top = frame.Y + (frame.Height - height * _scale) / 2 - 4;
        _occupied = new bool[(int)Math.Ceiling(frame.Width / 2), (int)Math.Ceiling(frame.Height / 2)];
        _lettering = new bool[_occupied.GetLength(0), _occupied.GetLength(1)];
    }

    public static IReadOnlyList<ReportItem> Draw(XGraphics g, ReportText text, ReportSketch sketch, XRect frame)
    {
        var renderer = new SketchRenderer(g, text, sketch, frame);
        renderer.Render();
        return renderer._legend;
    }

    private XPoint Page(double x, double y) =>
        new(_left + (x - _sketch.MinX) * _scale, _top + (_sketch.MaxY - y) * _scale);

    private static void CheckRange(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 4e12 || Math.Abs(y) > 4e12)
            throw new ArgumentException("Координата эскиза вне диапазона.");
    }

    private void Render()
    {
        var bounds = new Bounds();
        foreach (var s in _sketch.Segments)
        {
            s.EnsureValid();
            CheckRange(s.StartX, s.StartY);
            CheckRange(s.EndX, s.EndY);
            if (s.RadiusMm is double radius)
            {
                CheckRange(s.CentreX!.Value, s.CentreY!.Value);
                if (radius > 4e12 || !double.IsFinite(radius * _scale))
                    throw new ArgumentException("Радиус дуги эскиза вне диапазона.");
            }
            else if (s.StartX == s.EndX && s.StartY == s.EndY)
                throw new ArgumentException("Нулевая длина прямого элемента эскиза.");
            bounds.Include(s);
        }
        if ((bounds.MinX - _sketch.MinX) * _scale < -.01 || (bounds.MinY - _sketch.MinY) * _scale < -.01 ||
            (bounds.MaxX - _sketch.MaxX) * _scale > .01 || (bounds.MaxY - _sketch.MaxY) * _scale > .01)
            throw new ArgumentException("Границы отчётного эскиза обрезают геометрию.");
        if (!_axesOnly) CenterScene(bounds);
        if (string.IsNullOrWhiteSpace(_sketch.ProjectionNote))
        {
            DrawOrientation();
            if (_axesOnly) DrawDimensions(bounds);
        }
        foreach (var s in _sketch.Segments)
        {
            var pen = s.Role switch
            {
                ReportSegmentRole.Axis => _axis,
                ReportSegmentRole.Boundary => _boundary,
                ReportSegmentRole.Dimension => _dimension,
                ReportSegmentRole.Auxiliary => _auxiliary,
                _ => throw new ArgumentException("Неизвестная роль элемента эскиза.")
            };
            if (s.RadiusMm.HasValue) DrawArc(s, pen);
            else Stroke(pen, Page(s.StartX, s.StartY), Page(s.EndX, s.EndY));
        }
        // Explicit dimension text has priority over segment IDs. Anything which cannot be placed legibly
        // is preserved in a printable key with its model coordinates, not clipped to the sketch rectangle.
        var labels = new List<ReportMarker>(_sketch.Markers);
        foreach (var s in _sketch.Segments)
        {
            // Boundary and dimension titles describe individual strokes, not additional dimensions.
            if (s.Role != ReportSegmentRole.Axis || string.IsNullOrWhiteSpace(s.Label)) continue;
            var anchor = s.RadiusMm.HasValue ? PointOnArc(s, s.SweepRadians / 2) :
                new XPoint((s.StartX + s.EndX) / 2, (s.StartY + s.EndY) / 2);
            labels.Add(new(anchor.X, anchor.Y, s.Label));
        }
        foreach (var group in labels.GroupBy(m => (m.X, m.Y)))
        {
            var (x, y) = group.Key;
            CheckRange(x, y);
            // Two short annotations at exactly the same point share a single leader.
            if (group.Count() == 2 && group.All(m => m.Text.Length <= 16))
                Label(x, y, string.Join(" · ", group.Select(m => m.Text).Distinct()));
            else
                foreach (var marker in group) Label(x, y, marker.Text);
        }
        _g.DrawLine(Paper.Grid, _frame.Left, _frame.Bottom, _frame.Right, _frame.Bottom);
    }

    private void CenterScene(Bounds bounds)
    {
        // The common model reserves space for scaled SVG captions. PDF captions have a fixed point size.
        var left = Page(bounds.MinX, bounds.MinY).X;
        var right = Page(bounds.MaxX, bounds.MaxY).X;
        foreach (var marker in _sketch.Markers)
        {
            CheckRange(marker.X, marker.Y);
            if (marker.X < _sketch.MinX || marker.X > _sketch.MaxX) continue;
            var x = Page(marker.X, marker.Y).X;
            var width = marker.Text.Length <= 64 && !marker.Text.Any(char.IsControl)
                ? _text.Width(_g, marker.Text.Normalize(), Paper.Label) : 0;
            left = Math.Min(left, x);
            right = Math.Max(right, x + (width <= 174 ? width : 0));
        }
        if (right - left <= _frame.Width - 64)
            _left += Math.Max(_frame.X + 50 - left, (_frame.Left + _frame.Right - left - right) / 2);
    }

    private static XPoint PointOnArc(ReportSegment s, double angle)
    {
        // Rotate the start vector relative to its original position to avoid cancellation on shallow bends.
        var x = s.StartX - s.CentreX!.Value;
        var y = s.StartY - s.CentreY!.Value;
        var sin = Math.Sin(angle);
        var half = Math.Sin(angle / 2);
        var shift = -2 * half * half;
        return new(s.StartX + x * shift - y * sin, s.StartY + x * sin + y * shift);
    }

    private void DrawArc(ReportSegment s, XPen pen)
    {
        // Tangent cubics. For t = tan(|step| / 4), relative radial deviation <= 2t^6/27.
        // Limit to 30 degrees and a 0.005 pt theoretical error before PDF coordinate rounding.
        var radiusPt = s.RadiusMm!.Value * _scale;
        var limit = Math.Min(Math.PI / 6, 4 * Math.Atan(Math.Pow(.005 * 27 / (2 * radiusPt), 1d / 6)));
        var count = (int)Math.Ceiling(Math.Abs(s.SweepRadians) / limit);
        if (count is < 1 or > 128) throw new ArgumentException("Масштаб дуги вне диапазона эскиза.");
        var step = s.SweepRadians / count;
        var k = 4d / 3 * Math.Tan(step / 4) * _scale;
        var points = new XPoint[count * 3 + 1];
        var start = new XPoint(s.StartX, s.StartY);
        points[0] = Page(start.X, start.Y);
        for (var i = 0; i < count; i++)
        {
            var end = i + 1 == count ? new XPoint(s.EndX, s.EndY) : PointOnArc(s, (i + 1) * step);
            var b = Page(end.X, end.Y);
            var a = points[i * 3];
            points[i * 3 + 1] = new(a.X - k * (start.Y - s.CentreY!.Value), a.Y - k * (start.X - s.CentreX!.Value));
            points[i * 3 + 2] = new(b.X + k * (end.Y - s.CentreY.Value), b.Y + k * (end.X - s.CentreX.Value));
            points[i * 3 + 3] = b;
            start = end;
        }
        _g.DrawBeziers(pen, points);
        // Occupancy is only a 2 pt text-collision mask. Never use it for lengths, bounds or validation.
        var samples = Math.Clamp((int)Math.Ceiling(Math.Abs(s.SweepRadians) * radiusPt), 1, 1600);
        for (var i = 0; i <= samples; i++)
        {
            var p = PointOnArc(s, s.SweepRadians * i / samples);
            Mark(Page(p.X, p.Y));
        }
    }

    private void Stroke(XPen pen, XPoint a, XPoint b)
    {
        _g.DrawLine(pen, a, b);
        var n = Math.Max(1, (int)Math.Ceiling(double.Hypot(b.X - a.X, b.Y - a.Y)));
        for (var i = 0; i <= n; i++)
            Mark(new XPoint(a.X + (b.X - a.X) * i / n, a.Y + (b.Y - a.Y) * i / n));
    }

    private void Mark(XPoint point)
    {
        var x = (int)((point.X - _frame.X) / 2);
        var y = (int)((point.Y - _frame.Y) / 2);
        if ((uint)x < _occupied.GetLength(0) && (uint)y < _occupied.GetLength(1)) _occupied[x, y] = true;
    }

    private bool Reserve(XRect box, bool force = false)
    {
        if (!_frame.Contains(box)) return false;
        var x0 = Math.Max(0, (int)((box.Left - _frame.X) / 2) - 1);
        var y0 = Math.Max(0, (int)((box.Top - _frame.Y) / 2) - 1);
        var x1 = Math.Min(_occupied.GetLength(0), (int)((box.Right - _frame.X) / 2) + 2);
        var y1 = Math.Min(_occupied.GetLength(1), (int)((box.Bottom - _frame.Y) / 2) + 2);
        if (!force)
            for (var x = x0; x < x1; x++)
                for (var y = y0; y < y1; y++)
                    if (_occupied[x, y]) return false;
        for (var x = x0; x < x1; x++)
            for (var y = y0; y < y1; y++) _occupied[x, y] = _lettering[x, y] = true;
        return true;
    }

    private void DrawOrientation()
    {
        var ox = _frame.Left + 12;
        var oy = _frame.Top + 48;
        _g.DrawLine(_dimension, ox, oy, ox + 20, oy);
        _g.DrawLine(_dimension, ox, oy, ox, oy - 20);
        _g.DrawLines(_dimension, [new(ox + 16, oy - 2), new(ox + 20, oy), new(ox + 16, oy + 2)]);
        _g.DrawLines(_dimension, [new(ox - 2, oy - 16), new(ox, oy - 20), new(ox + 2, oy - 16)]);
        _text.Draw(_g, "X", Paper.Small, Paper.Secondary, ox + 23, oy + 3);
        _text.Draw(_g, "Y", Paper.Small, Paper.Secondary, ox - 2, oy - 24);
        Reserve(new(_frame.Left, _frame.Top, 50, 58), true);
    }

    private static string Mm(double n) => n.ToString("G10", CultureInfo.InvariantCulture).Replace('.', ',');

    private void DrawDimensions(Bounds bounds)
    {
        var a = Page(bounds.MinX, bounds.MaxY);
        var b = Page(bounds.MaxX, bounds.MinY);
        if (b.X > a.X)
        {
            var y = b.Y + 20;
            Stroke(_dimension, new(a.X, b.Y + 3), new(a.X, y + 4));
            Stroke(_dimension, new(b.X, b.Y + 3), new(b.X, y + 4));
            Stroke(_dimension, new(a.X - 3, y), new(b.X + 3, y));
            foreach (var x in new[] { a.X, b.X }) Stroke(_dimension, new(x - 2.5, y + 3), new(x + 2.5, y - 3));
            var label = Mm(bounds.MaxX - bounds.MinX);
            var width = _text.Width(_g, label, Paper.Label);
            var left = (a.X + b.X - width) / 2;
            var baseline = y + (b.X - a.X < width + 10 ? 12 : -4);
            _text.Draw(_g, label, Paper.Label, Paper.Text, left, baseline);
            Reserve(new(left - 1, baseline - 10, width + 2, 13), true);
        }
        if (b.Y > a.Y)
        {
            var x = b.X + 21;
            Stroke(_dimension, new(b.X + 3, a.Y), new(x + 4, a.Y));
            Stroke(_dimension, new(b.X + 3, b.Y), new(x + 4, b.Y));
            Stroke(_dimension, new(x, a.Y - 3), new(x, b.Y + 3));
            foreach (var y in new[] { a.Y, b.Y }) Stroke(_dimension, new(x - 2.5, y + 3), new(x + 2.5, y - 3));
            var label = Mm(bounds.MaxY - bounds.MinY);
            var width = _text.Width(_g, label, Paper.Label);
            var origin = new XPoint(x + (b.Y - a.Y < width + 10 ? 12 : -4), (a.Y + b.Y + width) / 2);
            var state = _g.Save();
            _g.RotateAtTransform(-90, origin);
            _text.Draw(_g, label, Paper.Label, Paper.Text, origin.X, origin.Y);
            _g.Restore(state);
            Reserve(new(origin.X - 10, origin.Y - width - 1, 13, width + 2), true);
        }
    }

    private void Label(double x, double y, string raw)
    {
        var text = _text.Field(raw);
        if (string.IsNullOrWhiteSpace(text)) return;
        var p = Page(x, y);
        if (_frame.Contains(p) && !text.Contains('\n') && text.Length <= 64 && Place(p, text)) return;
        var key = "М" + (_legend.Count + 1).ToString(CultureInfo.InvariantCulture);
        if (_frame.Contains(p)) Place(p, key);
        _legend.Add(new ReportItem($"{key}  ({Mm(x)}; {Mm(y)})", text));
    }

    private bool CrossesText(XPoint from, XPoint to)
    {
        var steps = (int)Math.Ceiling(double.Hypot(from.X - to.X, from.Y - to.Y));
        for (var i = 0; i < steps; i++)
        {
            var x = (int)((from.X - _frame.X + (to.X - from.X) * i / steps) / 2);
            var y = (int)((from.Y - _frame.Y + (to.Y - from.Y) * i / steps) / 2);
            if ((uint)x < _lettering.GetLength(0) && (uint)y < _lettering.GetLength(1) && _lettering[x, y])
                return true;
        }
        return false;
    }

    private bool Place(XPoint p, string label)
    {
        var width = _text.Width(_g, label, Paper.Label) + 6;
        if (width > 180) return false;
        if (Reserve(new(p.X - 3, p.Y - 10, width, 14)))
        {
            _text.Draw(_g, label, Paper.Label, Paper.Text, p.X, p.Y);
            return true;
        }
        foreach (var gap in new[] { 5, 19, 34 })
        {
            foreach (var box in new XRect[]
            {
                new(p.X + gap, p.Y - 7, width, 14), new(p.X - gap - width, p.Y - 7, width, 14),
                new(p.X - width / 2, p.Y - 14 - gap, width, 14), new(p.X - width / 2, p.Y + gap, width, 14),
                new(p.X + gap, p.Y - 14 - gap, width, 14), new(p.X - gap - width, p.Y - 14 - gap, width, 14),
                new(p.X + gap, p.Y + gap, width, 14), new(p.X - gap - width, p.Y + gap, width, 14)
            })
            {
                var anchor = new XPoint(Math.Clamp(p.X, box.Left, box.Right), Math.Clamp(p.Y, box.Top, box.Bottom));
                if (!_frame.Contains(box) || gap > 5 && CrossesText(p, anchor) || !Reserve(box)) continue;
                if (gap > 5) Stroke(_dimension, p, anchor);
                _text.Draw(_g, label, Paper.Label, Paper.Text, box.Left + 3, box.Top + 10);
                return true;
            }
        }
        return false;
    }

    private sealed class Bounds
    {
        public double MinX { get; private set; } = double.PositiveInfinity;
        public double MinY { get; private set; } = double.PositiveInfinity;
        public double MaxX { get; private set; } = double.NegativeInfinity;
        public double MaxY { get; private set; } = double.NegativeInfinity;

        public void Include(ReportSegment s)
        {
            Add(s.StartX, s.StartY);
            Add(s.EndX, s.EndY);
            if (s.RadiusMm is not double radius) return;
            var cx = s.CentreX!.Value;
            var cy = s.CentreY!.Value;
            var start = Math.Atan2(s.StartY - cy, s.StartX - cx);
            // Exact cardinal extrema of the directed arc; never infer them from the drawing path.
            for (var i = 0; i < 4; i++)
            {
                var distance = (i * Math.PI / 2 - start) * Math.Sign(s.SweepRadians);
                distance = (distance % Math.Tau + Math.Tau) % Math.Tau;
                if (distance <= Math.Abs(s.SweepRadians))
                    Add(cx + (i == 0 ? radius : i == 2 ? -radius : 0),
                        cy + (i == 1 ? radius : i == 3 ? -radius : 0));
            }
        }

        private void Add(double x, double y)
        {
            MinX = Math.Min(MinX, x);
            MaxX = Math.Max(MaxX, x);
            MinY = Math.Min(MinY, y);
            MaxY = Math.Max(MaxY, y);
        }
    }
}
