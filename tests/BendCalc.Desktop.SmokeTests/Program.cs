using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BendCalc.Desktop;
using BendCalc.Desktop.Presentation;

internal static class Program
{
    private static int checks;

    [STAThread]
    static void Main()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows STA desktop required.");
        using var trace = new StringWriter();
        using var listener = new TextWriterTraceListener(trace);
        var source = PresentationTraceSources.DataBindingSource;
        source.Switch.Level = SourceLevels.Error;
        source.Listeners.Add(listener);
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var main = new MainWindow { ShowActivated = false, ShowInTaskbar = false };
        main.Show();
        Pump(main);
        var workspace = (Workspace)main.DataContext;
        var sketch = (Sketch)main.FindName("Diagram");
        Check(sketch.IsLoaded && sketch.ActualWidth > 120 && sketch.ActualHeight > 90, "Sketch is hidden");
        Check(sketch.Drawing?.Model?.Segments.Count == 5, "Expected both bends of the default bracket");
        var result = (TextBlock)main.FindName("LengthResult");
        Check(result.Text.StartsWith("198,849", StringComparison.Ordinal), "Incorrect initial length display");
        var input = Children<TextBox>(main).First(x => x.DataContext is Field { Key: "H" });
        Capture(main, "geometry");
        input.SetCurrentValue(TextBox.TextProperty, "52,25");
        Pump(main);
        Check(result.Text.StartsWith("203,349", StringComparison.Ordinal), "Length did not update after typing");
        input.SetCurrentValue(TextBox.TextProperty, "");
        Pump(main);
        Check(workspace.Drawing.Model == null && sketch.Drawing?.Model == null && result.Text == "—",
            "Stale result or diagram after deleting input");
        Check(workspace.Drawing.Diagnostics.First().Code == "BC-001", "Missing diagnostic code");
        Capture(main, "validation");
        workspace.Undo();
        Pump(main);
        Check(result.Text.StartsWith("203,349", StringComparison.Ordinal), "Undo did not rebind fields");
        workspace.Redo();
        Pump(main);
        Check(result.Text == "—", "Redo restored a stale result");
        workspace.Undo();
        var original = workspace.Drawing.Model;
        sketch.Zoom(1.5);
        sketch.Pan(30, -10);
        sketch.Fit();
        Pump(main);
        Check(ReferenceEquals(original, workspace.Drawing.Model), "Zoom changed model");
        main.Width = 840;
        main.Height = 595;
        Pump(main);
        Check(sketch.ActualWidth > 120 && sketch.ActualHeight > 90, "Sketch clipped at narrow size");
        Capture(main, "narrow");
        main.Width = 1366;
        main.Height = 840;
        var picker = (ListBox)main.FindName("FormPicker");
        foreach (var form in workspace.Catalog)
        {
            picker.SetCurrentValue(ListBox.SelectedItemProperty, form);
            Pump(main);
            Check(workspace.Drawing.Model?.TemplateId == form.Id, "Catalog selection failure: " + form.Id);
            var bitmap = new RenderTargetBitmap(640, 480, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(sketch);
            Check(sketch.VisibleDimensions > 0, "Missing dimension labels: " + form.Id);
        }
        workspace.SelectForm("GEO-T03");
        workspace.EditAsChain();
        Pump(main);
        Check(workspace.IsChain && workspace.Links.Count == 5, "Chain conversion failed");
        Capture(main, "chain");
        var tabs = (TabControl)main.FindName("Modes");
        tabs.SelectedIndex = 1;
        Pump(main);
        foreach (var tool in workspace.Methods)
        {
            workspace.ActiveMethod = tool;
            workspace.LoadExample();
            Pump(main);
            Check(workspace.Evaluation.Values.Count > 0, "Method did not show example: " + tool.Id);
        }
        Capture(main, "methods");
        tabs.SelectedIndex = 2;
        workspace.Cutting.LoadExample();
        Pump(main);
        var cut = workspace.Cutting.CalculateAsync();
        var frame = new DispatcherFrame();
        _ = cut.ContinueWith(_ => main.Dispatcher.BeginInvoke(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        cut.GetAwaiter().GetResult();
        Pump(main);
        Check(workspace.Cutting.Bars.Count == 1, "No cutting plan");
        Check(Children<DataGrid>(main).Any(g => g.Items.Count == 2), "Cutting table bindings failed");
        Capture(main, "cutting");
        var help = new HelpWindow("BC-005") { ShowInTaskbar = false, ShowActivated = false };
        help.Show();
        Pump(help);
        Check(Children<TextBox>(help).Any(b => b.Text == "BC-005"), "Help did not open at diagnostic");
        Capture(help, "help");
        help.Close();
        workspace.NewDocument();
        main.Close();
        app.Shutdown();
        source.Listeners.Remove(listener);
        listener.Flush();
        Check(string.IsNullOrWhiteSpace(trace.ToString()), "Binding errors: " + trace);
        Console.WriteLine($"PASS Desktop WPF: {checks} checks; {Environment.OSVersion}; STA.");
    }

    static void Capture(Window window, string name)
    {
        // Only the test window, with synthetic input; never a desktop screenshot.
        if (Environment.GetEnvironmentVariable("BENDCALC_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),
            (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new FileStream(Path.Combine(folder, name + ".png"), FileMode.CreateNew, FileAccess.Write);
        png.Save(output);
    }

    static void Check(bool success, string message)
    {
        checks++;
        if (!success) throw new InvalidOperationException(message);
    }

    static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) yield return typed;
            foreach (var descendant in Children<T>(child)) yield return descendant;
        }
    }
}
