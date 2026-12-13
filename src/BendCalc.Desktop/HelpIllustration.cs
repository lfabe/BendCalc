using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

/// <summary>Renders only bundled drawing commands. No XAML loading or image/network lookup.</summary>
internal static class HelpIllustration
{
    private static readonly CultureInfo Language = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly FontFamily Face = new("Segoe UI");

    public static DrawingImage Render(HelpDiagram diagram)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            // The white frame fixes the coordinate system, including genuine whitespace.
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 640, 260));
            foreach (var stroke in diagram.Strokes)
            {
                var path = System.Windows.Media.Geometry.Parse(stroke.Data);
                var pen = stroke.Width > 0 ? new Pen(Ink(stroke.Color), stroke.Width)
                {
                    LineJoin = PenLineJoin.Round,
                    DashStyle = stroke.Dashed ? new DashStyle([3.5, 2.5], 0) : DashStyles.Solid
                } : null;
                dc.DrawGeometry(stroke.Fill is null ? null : Ink(stroke.Fill), pen, path);
            }
            foreach (var label in diagram.Labels)
            {
                var ink = Ink(label.Color);
                var type = new Typeface(Face, FontStyles.Normal, label.Strong ? FontWeights.SemiBold : FontWeights.Normal,
                    FontStretches.Normal);
                // Convert the actual glyph outlines to vectors. Their centres stay put at any screen DPI or zoom.
                var text = new FormattedText(label.Text, Language, FlowDirection.LeftToRight, type, label.Size, ink, 1)
                    { TextAlignment = TextAlignment.Center };
                var outline = text.BuildGeometry(new Point());
                var box = outline.Bounds;
                if (box.IsEmpty) continue;
                dc.PushTransform(new TranslateTransform(label.X - box.X - box.Width / 2, label.Y - box.Y - box.Height / 2));
                dc.DrawGeometry(ink, null, outline);
                dc.Pop();
            }
        }
        var source = new DrawingImage(drawing);
        source.Freeze();
        return source;
    }

    private static SolidColorBrush Ink(string color) => new((Color)ColorConverter.ConvertFromString(color));
}
