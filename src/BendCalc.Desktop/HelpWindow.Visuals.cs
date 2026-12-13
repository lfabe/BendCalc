using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

public partial class HelpWindow
{
    private const int MaximumZoom = 6;
    private int zoomStep;
    private readonly Dictionary<string, (HelpDiagram? Diagram, DrawingImage? Image)> pictures = new(StringComparer.Ordinal);
    private sealed record Step(string Number, string Action);

    private void PresentArticle(HelpPage page)
    {
        if (Inspection.Visibility == Visibility.Visible) LeaveInspection(false);
        TopicTitle.Text = page.Title;
        QuickSteps.ItemsSource = HelpQuick.For(page).Select((action, i) => new Step($"{i + 1}.", action)).ToArray();
        Details.IsExpanded = false;
        TopicText.Text = page.Text;
        TopicText.Select(0, 0);
        UpdateDetailHint();

        // Optional illustrations are intentional. A previous topic must never lend its drawing to a new article.
        if (!pictures.TryGetValue(page.Id, out var picture))
        {
            var data = HelpDiagrams.For(page);
            picture = (data, data is null ? null : HelpIllustration.Render(data));
            pictures.Add(page.Id, picture);
        }
        var diagram = picture.Diagram;
        Illustration.Source = picture.Image;
        FigureCaption.Text = diagram?.Caption ?? "";
        AutomationProperties.SetName(Illustration, diagram?.Alt ?? "");
        FigureBlock.Visibility = diagram is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ArrangeArticle(object sender, SizeChangedEventArgs e)
    {
        // At high DPI the article may have just a few lines of room. Keep the drawing on the first screen.
        bool compact = e.NewSize.Width < 475 || e.NewSize.Height < 465;
        Grid.SetRow(FigureBlock, compact ? 0 : 1);
        Grid.SetRow(QuickSteps, compact ? 1 : 0);
    }

    private void DetailsChanged(object sender, RoutedEventArgs e) => UpdateDetailHint();

    private void UpdateDetailHint()
    {
        // The retained reference text is searchable even when the compact view is showing.
        bool detailOnly = !Details.IsExpanded && position >= 0 && Matches.Items.Count > 0 &&
            Matches.Items.Contains(history[position]) && Help.DetailMatch(history[position], Search.Text);
        DetailHint.Visibility = detailOnly ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenFigure(object sender, RoutedEventArgs e)
    {
        if (Illustration.Source is null) return;
        zoomStep = 0;
        LargeFigure.Source = Illustration.Source;
        AutomationProperties.SetName(LargeFigure, AutomationProperties.GetName(Illustration));
        Reader.Visibility = Visibility.Collapsed;
        Inspection.Visibility = Visibility.Visible;
        UpdateLayout();
        ApplyScale();
        FigureViewport.ScrollToHome();
        FigureViewport.Focus();
        e.Handled = true;
    }

    private void CloseFigure(object sender, RoutedEventArgs e) => LeaveInspection(true);
    private void LeaveInspection(bool focusButton)
    {
        Inspection.Visibility = Visibility.Collapsed;
        LargeFigure.Source = null;
        AutomationProperties.SetName(LargeFigure, "");
        Reader.Visibility = Visibility.Visible;
        if (focusButton)
        {
            ExpandFigure.Focus();
            ExpandFigure.BringIntoView();
        }
    }

    private void ResizeFigure(object sender, SizeChangedEventArgs e) => ApplyScale();
    private void ReduceImage(object sender, RoutedEventArgs e) => ScaleBy(-1);
    private void EnlargeImage(object sender, RoutedEventArgs e) => ScaleBy(1);
    private void FitImage(object sender, RoutedEventArgs e) => ScaleBy(-MaximumZoom);

    private void ApplyScale()
    {
        if (LargeFigure?.Source is not { } source || FigureViewport.ActualWidth < 10 || FigureViewport.ActualHeight < 10) return;
        // Work in device-independent units and reserve a little space for layout rounding.
        double fit = Math.Min((FigureViewport.ActualWidth - 4) / source.Width, (FigureViewport.ActualHeight - 4) / source.Height);
        double scale = fit * Math.Pow(1.35, zoomStep);
        LargeFigure.Width = source.Width * scale;
        LargeFigure.Height = source.Height * scale;
        ZoomLabel.Text = $"{scale * 100:0} %";
        Magnify.IsEnabled = zoomStep < MaximumZoom;
        Reduce.IsEnabled = FitFigure.IsEnabled = zoomStep > 0;
    }

    private void ScaleBy(int delta)
    {
        var next = Math.Clamp(zoomStep + delta, 0, MaximumZoom);
        if (next == zoomStep) return;
        double x = FigureViewport.ScrollableWidth > 0
            ? (FigureViewport.HorizontalOffset + FigureViewport.ViewportWidth / 2) / FigureViewport.ExtentWidth : .5;
        double y = FigureViewport.ScrollableHeight > 0
            ? (FigureViewport.VerticalOffset + FigureViewport.ViewportHeight / 2) / FigureViewport.ExtentHeight : .5;
        zoomStep = next;
        ApplyScale();
        FigureViewport.UpdateLayout();
        FigureViewport.ScrollToHorizontalOffset(Math.Max(0, x * FigureViewport.ExtentWidth - FigureViewport.ViewportWidth / 2));
        FigureViewport.ScrollToVerticalOffset(Math.Max(0, y * FigureViewport.ExtentHeight - FigureViewport.ViewportHeight / 2));
        FigureViewport.Focus();
    }

    private void ZoomWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Delta == 0) return;
        ScaleBy(Math.Sign(e.Delta));
        e.Handled = true;
    }

    private bool InspectKey(Key key)
    {
        switch (key)
        {
            case Key.Escape: LeaveInspection(true); return true;
            case Key.Add or Key.OemPlus: ScaleBy(1); return true;
            case Key.Subtract or Key.OemMinus: ScaleBy(-1); return true;
            case Key.Home or Key.D0 or Key.NumPad0: ScaleBy(-MaximumZoom); return true;
            case Key.F1:
            case Key.F or Key.D when Keyboard.Modifiers == ModifierKeys.Control:
            case Key.Left or Key.Right when Keyboard.Modifiers == ModifierKeys.Alt:
                LeaveInspection(false);
                break;
        }
        return false;
    }
}
