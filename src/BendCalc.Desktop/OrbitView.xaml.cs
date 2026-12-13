using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;

namespace BendCalc.Desktop;

public partial class OrbitView : UserControl
{
    public static readonly DependencyProperty SceneProperty =
        DependencyProperty.Register(nameof(Scene), typeof(CurveScene), typeof(OrbitView));
    public static readonly DependencyProperty HighlightProperty =
        DependencyProperty.Register(nameof(Highlight), typeof(string), typeof(OrbitView));
    public CurveScene? Scene { get => (CurveScene?)GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public string? Highlight { get => (string?)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }

    public OrbitView() => InitializeComponent();
    public void Fit() => Surface.Fit();
    public void Rotate(double yaw, double tilt) => Surface.Rotate(yaw, tilt);
    public void Zoom(double factor) => Surface.Zoom(factor);
    private void Reset(object sender, RoutedEventArgs e) => Fit();
    private void In(object sender, RoutedEventArgs e) => Zoom(1.25);
    private void Out(object sender, RoutedEventArgs e) => Zoom(.8);
    private void Iso(object sender, RoutedEventArgs e) => Surface.Look(CurveScene.DefaultAzimuth, CurveScene.DefaultElevation);
    private void Plan(object sender, RoutedEventArgs e) => Surface.Look(0, Math.PI / 2);
    private void Front(object sender, RoutedEventArgs e) => Surface.Look(0, 0);
    private void Side(object sender, RoutedEventArgs e) => Surface.Look(-Math.PI / 2, 0);
}

public sealed class OrbitSketch : FrameworkElement
{
    public static readonly DependencyProperty SceneProperty = DependencyProperty.Register(nameof(Scene),
        typeof(CurveScene), typeof(OrbitSketch), new FrameworkPropertyMetadata(null,
            FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((OrbitSketch)d).Fit()));
    public static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(nameof(Highlight),
        typeof(string), typeof(OrbitSketch), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public CurveScene? Scene { get => (CurveScene?)GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public string? Highlight { get => (string?)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }
    private double azimuth, elevation, scale = 1;
    private Vector pan;
    private Point drag;
    private bool rotate;
    private ProjectedCurve? view;
    private static readonly Pen Axis = new(Brushes.DarkSlateGray, 1.7);
    private static readonly Pen Accent = new(Brushes.DarkOrange, 3);

    public void Look(double yaw, double tilt)
    {
        azimuth = yaw;
        elevation = tilt;
        scale = 1;
        pan = default;
        view = null;
        InvalidateVisual();
    }
    public void Fit()
    {
        if (Scene?.Planar == true) Look(0, Math.PI / 2);
        else Look(CurveScene.DefaultAzimuth, CurveScene.DefaultElevation);
    }
    public void Rotate(double yaw, double tilt)
    {
        azimuth = Math.IEEERemainder(azimuth + yaw, Math.Tau);
        elevation = Math.Clamp(elevation + tilt, -Math.PI / 2, Math.PI / 2);
        view = null;
        InvalidateVisual();
    }
    public void Zoom(double factor)
    {
        scale = Math.Clamp(scale * factor, .08, 200);
        InvalidateVisual();
    }
    private void MoveBy(Vector delta)
    {
        pan += delta;
        InvalidateVisual();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        Focus();
        if (e.ClickCount > 1) Fit();
        else { drag = e.GetPosition(this); rotate = e.ChangedButton == MouseButton.Left; CaptureMouse(); }
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        var here = e.GetPosition(this);
        var delta = here - drag;
        drag = here;
        if (rotate) Rotate(delta.X * .012, -delta.Y * .012); else MoveBy(delta);
        e.Handled = true;
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (IsMouseCaptured) { ReleaseMouseCapture(); e.Handled = true; }
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Zoom(e.Delta > 0 ? 1.16 : 1 / 1.16);
        e.Handled = true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        void Step(int x, int y)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) MoveBy(new Vector(x * 15, -y * 15));
            else Rotate(x * .12, y * .12);
        }
        switch (e.Key)
        {
            case Key.Left: Step(-1, 0); break;
            case Key.Right: Step(1, 0); break;
            case Key.Up: Step(0, 1); break;
            case Key.Down: Step(0, -1); break;
            case Key.Add or Key.OemPlus: Zoom(1.25); break;
            case Key.Subtract or Key.OemMinus: Zoom(.8); break;
            case Key.Home: Fit(); break;
            default: return;
        }
        e.Handled = true;
    }
    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.White, IsKeyboardFocused ? Accent : null, new Rect(RenderSize));
        if (Scene is not { } scene || ActualWidth < 40 || ActualHeight < 40) return;
        view ??= scene.Project(azimuth, elevation);
        var w = view.MaxX - view.MinX;
        var h = view.MaxY - view.MinY;
        var k = Math.Min((ActualWidth - 34) / w, (ActualHeight - 34) / h) * scale;
        if (!double.IsFinite(k) || k <= 0)
        {
            Text(dc, "Выберите другой вид.", new Point(10, 8), Brushes.SlateGray);
            return;
        }
        var center = new Point(ActualWidth / 2, ActualHeight / 2) + pan;
        Point Map(Point2 point) => new(center.X + (point.X - view.MinX - w / 2) * k,
            center.Y - (point.Y - view.MinY - h / 2) * k);

        foreach (var stroke in view.Strokes)
        {
            if (stroke.Points.Count < 2) continue;
            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(Map(stroke.Points[0]), false, false);
                for (int i = 1; i < stroke.Points.Count; i++) ctx.LineTo(Map(stroke.Points[i]), true, true);
            }
            line.Freeze();
            dc.DrawGeometry(null, stroke.Id == Highlight ? Accent : Axis, line);
        }
        var start = Map(view.Strokes[0].Points[0]); var end = Map(view.Strokes[^1].Points[^1]);
        dc.DrawEllipse(Brushes.Teal, null, start, 4, 4);
        if ((end - start).Length > 4) dc.DrawEllipse(Brushes.White, Axis, end, 4, 4);
        if (ActualWidth > 160 && ActualHeight > 95)
        {
            Point origin = new(39, ActualHeight - 39);
            void Guide(string label, ViewPoint vector, Brush brush)
            {
                var axis = CurveScene.Vector(vector, azimuth, elevation);
                var d = new Vector(axis.X, -axis.Y);
                if (d.Length < .12) return;
                dc.DrawLine(new Pen(brush, 1.4), origin, origin + d * 23);
                Text(dc, label, origin + d * 30 - new Vector(4, 7), brush);
            }
            Guide("X", new(1, 0, 0), Brushes.Firebrick);
            Guide("Y", new(0, 1, 0), Brushes.DarkGreen);
            Guide("Z", new(0, 0, 1), Brushes.RoyalBlue);
        }
    }
    private void Text(DrawingContext dc, string value, Point point, Brush brush) =>
        dc.DrawText(new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), point);
}
