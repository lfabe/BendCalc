using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BendCalc.Desktop;
using BendCalc.Desktop.Presentation;

internal static partial class Program
{
    private static void VisualHelpChecks(MainWindow main)
    {
        var workspace = (Workspace)main.DataContext;
        var before = workspace.Drawing.Model;
        bool dirty = workspace.IsDirty;
        var help = HelpWindow.ForTopic("tutorial");
        help.Owner = main;
        help.ShowActivated = false;
        help.ShowInTaskbar = false;
        help.Show();
        try
        {
            Pump(help);
            T Find<T>(string name) where T : FrameworkElement =>
                help.FindName(name) as T ?? throw new InvalidOperationException("Missing guide control " + name);
            var points = Find<ItemsControl>("QuickSteps");
            var image = Find<Image>("Illustration");
            var caption = Find<TextBlock>("FigureCaption");
            var details = Find<Expander>("Details");
            var text = Find<TextBox>("TopicText");
            var topics = Find<ListBox>("Topics");
            var body = Find<ScrollViewer>("Body");
            void Click(string name)
            {
                var action = Find<Button>(name);
                Check(action.IsEnabled && action.IsVisible, "Visual action unavailable: " + name);
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(help);
            }
            void Inspect(string id, bool expectPicture = true)
            {
                HelpWindow.OpenTopic(main, id);
                Pump(help);
                var article = Help.Find(id) ?? throw new InvalidOperationException("Unknown article " + id);
                var steps = HelpQuick.For(article);
                Check(topics.SelectedItem is HelpPage selected && selected.Id == id &&
                    topics.Items.Count == Help.All.Count && Find<TextBox>("Search").Text == "",
                    "Illustrated article lost its context: " + id);
                Check(!details.IsExpanded && !text.IsVisible && text.Text == article.Text &&
                    points.IsVisible && points.Items.Count == steps.Count && steps.Count > 0 &&
                    steps.All(step => Children<TextBlock>(points).Any(block => block.Text == step)),
                    "Initial article did not isolate short instructions from full text: " + id);
                var diagram = HelpDiagrams.For(article);
                if (diagram is null)
                {
                    Check(!expectPicture && !image.IsVisible && image.Source is null && !caption.IsVisible &&
                        !Find<Button>("ExpandFigure").IsVisible, "Missing or stale diagram: " + id);
                    return;
                }
                Check(image.IsVisible && image.Source is DrawingImage { IsFrozen: true } drawing &&
                    drawing.Width >= 640 && drawing.Height >= 260 && image.ActualWidth > 100 && image.ActualHeight > 40 &&
                    !string.IsNullOrWhiteSpace(diagram.Alt) && AutomationProperties.GetName(image) == diagram.Alt &&
                    caption.IsVisible && caption.Text == diagram.Caption, "Wrong vector, caption or accessible description: " + id);
                Check(body.ScrollableWidth < 1, "Article has an unexpected horizontal scroll: " + id);
            }

            Inspect("tutorial");
            Capture(help, "visual-help-tutorial");
            var search = Find<TextBox>("Search");
            var matched = Find<ListBox>("Matches");
            var hint = Find<TextBlock>("DetailHint");
            search.Text = "расчет 18,8496";
            matched.SelectedItem = Help.Find("tutorial");
            Pump(help);
            Check(hint.IsVisible && !details.IsExpanded, "No clue that search matched only hidden text");
            details.IsExpanded = true; Pump(help);
            Check(!hint.IsVisible && text.Text.Contains("18,8496"), "Details did not reveal the matching text");
            details.IsExpanded = false;
            search.Text = "пройти обучение";
            Pump(help);
            Check(!hint.IsVisible, "Visible instruction was reported as hidden");
            search.Clear();
            var source = image.Source;
            Inspect("sheet");
            Check(!ReferenceEquals(source, image.Source), "Sheet retained the bracket illustration");
            var sheetSource = image.Source;
            Capture(help, "visual-help-sheet");
            details.IsExpanded = true;
            Pump(help);
            Check(text.IsVisible && text.Text == Help.Find("sheet")!.Text, "Full sheet instructions were lost");
            details.BringIntoView(new Rect(0, 0, 5, 5));
            Pump(help);
            Capture(help, "visual-help-details");
            Click("BackButton");
            Check(ReferenceEquals(image.Source, source) && !details.IsExpanded && topics.SelectedItem is HelpPage { Id: "tutorial" },
                "Back did not reuse the cached compact tutorial");
            Click("ForwardButton");
            Check(ReferenceEquals(image.Source, sheetSource) && topics.SelectedItem is HelpPage { Id: "sheet" } &&
                !details.IsExpanded, "Forward did not reuse the cached compact sheet");
            var distinct = new HashSet<string>(StringComparer.Ordinal);
            var gallery = new List<(string Id, DrawingImage Image)>();
            foreach (var page in Help.All)
            {
                var item = HelpDiagrams.For(page);
                if (item is null || !distinct.Add(JsonSerializer.Serialize(item))) continue;
                Inspect(page.Id);
                gallery.Add((page.Id, (DrawingImage)image.Source));
            }
            CaptureGallery(gallery);
            foreach (var template in workspace.Catalog) Inspect(template.Id);
            Inspect("GEO-T03");
            Capture(help, "visual-help-template");
            var without = Help.All.FirstOrDefault(page => HelpDiagrams.For(page) is null);
            if (without != null) Inspect(without.Id, false);
            help.Width = 660;
            help.Height = 495;
            Inspect("tutorial");
            Check(image.TranslatePoint(new Point(0, 0), body).Y < body.ActualHeight,
                "Diagram pushed beyond first screen at narrow size");
            Capture(help, "visual-help-narrow");
            var thumb = image.ActualWidth;
            Click("ExpandFigure");
            var zoom = Find<Image>("LargeFigure");
            Check(zoom.IsVisible && zoom.ActualWidth > thumb && ReferenceEquals(zoom.Source, image.Source) &&
                AutomationProperties.GetName(zoom) == AutomationProperties.GetName(image), "No accessible enlarged view");
            Capture(help, "visual-help-enlarged");
            double fitted = zoom.ActualWidth;
            Click("Magnify");
            Check(zoom.ActualWidth > fitted, "Zoom did not enlarge the vector");
            Click("FitFigure");
            Check(Math.Abs(zoom.ActualWidth - fitted) <= 1, "Fit did not restore all of the diagram");
            Click("ReturnToArticle");
            Check(!zoom.IsVisible && image.IsVisible && topics.IsVisible, "Returning from illustration hid the guide");
            Inspect("BC-005", false);
            Check(ReferenceEquals(before, workspace.Drawing.Model) && dirty == workspace.IsDirty,
                "Illustration navigation altered the active calculation");
        }
        finally { help.Close(); }
    }

    private static void CaptureGallery(List<(string Id, DrawingImage Image)> drawings)
    {
        // Render the actual reader vectors, not another drawing implementation. All data are bundled examples.
        if (Environment.GetEnvironmentVariable("BENDCALC_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        int page = 0;
        foreach (var batch in drawings.Chunk(6))
        {
            int rows = (batch.Length + 1) / 2;
            var canvas = new DrawingVisual();
            using (var dc = canvas.RenderOpen())
            {
                dc.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, 1320, rows * 302));
                for (int i = 0; i < batch.Length; i++)
                {
                    int x = i % 2 * 660, y = i / 2 * 302;
                    var id = new FormattedText(batch[i].Id, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 15, Brushes.Black, 1);
                    dc.DrawText(id, new Point(x + 10, y + 5));
                    dc.DrawImage(batch[i].Image, new Rect(x + 10, y + 30, 640, 260));
                }
            }
            var bitmap = new RenderTargetBitmap(1320, rows * 302, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(canvas);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = new FileStream(Path.Combine(folder, $"visual-help-atlas-{++page:00}.png"),
                FileMode.CreateNew, FileAccess.Write);
            png.Save(output);
        }
    }
}
