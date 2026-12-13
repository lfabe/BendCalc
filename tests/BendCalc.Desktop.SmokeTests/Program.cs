using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BendCalc.Desktop;
using BendCalc.Desktop.Presentation;

internal static partial class Program
{
    private static int checks;

    [STAThread]
    static void Main()
    {
        long startup = Stopwatch.GetTimestamp();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows STA desktop required.");
        using var trace = new StringWriter();
        using var listener = new TextWriterTraceListener(trace);
        var source = PresentationTraceSources.DataBindingSource;
        source.Switch.Level = SourceLevels.Error;
        source.Listeners.Add(listener);
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { ShowActivated = false, ShowInTaskbar = false };
        main.Show();
        Pump(main);
        Check(app.Windows.Count == 1 && ReferenceEquals(app.MainWindow, main), "Unexpected secondary startup window");
        var workspace = (Workspace)main.DataContext;
        var sketch = (Sketch)main.FindName("Diagram");
        Check(sketch.IsLoaded && sketch.ActualWidth > 120 && sketch.ActualHeight > 90, "Sketch is hidden");
        Check(sketch.Drawing?.Model?.Segments.Count == 5, "Expected both bends of the default bracket");
        Target(sketch).Render(sketch);
        double firstFrame = Stopwatch.GetElapsedTime(startup).TotalMilliseconds;
        var result = (TextBlock)main.FindName("LengthResult");
        Check(result.Text.StartsWith("198,849", StringComparison.Ordinal), "Incorrect initial length display");
        Check(main.FindName("OutputButton") is Button { IsVisible: true }, "Output settings button is hidden");
        var previousModel = workspace.Drawing.Model;
        var preferences = new OutputPreferences(workspace.DisplayUnits);
        var outputDialog = new OutputWindow(preferences) { ShowInTaskbar = false, ShowActivated = false };
        outputDialog.Show();
        Pump(outputDialog);
        ((ComboBox)outputDialog.FindName("LengthChoice")).SetCurrentValue(ComboBox.SelectedValueProperty, "Centimeter");
        ((ComboBox)outputDialog.FindName("DigitsChoice")).SetCurrentValue(ComboBox.SelectedIndexProperty, 3);
        ((ComboBox)outputDialog.FindName("SeparatorChoice")).SetCurrentValue(ComboBox.SelectedValueProperty, "Point");
        Pump(outputDialog);
        Check(preferences.Value == new OutputFormat(OutputLengthUnit.Centimeter, DecimalPlaces: 3, Separator: OutputSeparator.Point)
            && Children<TextBlock>(outputDialog).Any(t => t.Text.Contains("2.540 см"))
            && result.Text == "198,8496 мм" && !workspace.IsDirty, "Output draft has no preview or leaks to project");
        Capture(outputDialog, "units");
        outputDialog.Close();
        workspace.ChooseOutput(preferences.Value);
        Pump(main);
        Check(result.Text == "19.885 см" && ReferenceEquals(previousModel, workspace.Drawing.Model)
            && OutputUnits.Current == preferences.Value, "Formatting changed the model or is not shared");
        workspace.Undo();
        Pump(main);
        Check(result.Text == "198,8496 мм" && !workspace.IsDirty && OutputUnits.Current == OutputFormat.Default,
            "Undo did not restore output settings");
        var input = Children<TextBox>(main).First(x => x.DataContext is Field { Key: "H" });
        Check(Children<Button>(main).Any(b => b.Content?.ToString() == "Координаты и шаблоны…"),
            "Coordinate editor not reachable");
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
        Check(main.FindName("ChainList") is ListBox { Items.Count: 5 } list && VirtualizingPanel.GetIsVirtualizing(list),
            "Long imported chain does not have a bounded editor");
        Capture(main, "chain");
        var tabs = (TabControl)main.FindName("Modes");
        tabs.SelectedItem = main.FindName("ToolsTab");
        Pump(main);
        Check(Children<Button>(main).Any(b => b.Content?.ToString() == "Профили…") &&
            Children<Button>(main).Any(b => b.Content?.ToString() == "Листовая развёртка…"),
            "Profile and strip editors have no entry point");
        foreach (var tool in workspace.Methods)
        {
            workspace.ActiveMethod = tool;
            workspace.LoadExample();
            Pump(main);
            Check(workspace.Evaluation.Values.Count > 0, "Method did not show example: " + tool.Id);
        }
        Capture(main, "methods");
        workspace.ActiveMethod = workspace.Methods.Single(m => m.Id == "sheet.radius.ssab.700mcd-e");
        Pump(main);
        ComboBox Option(string key) => Children<ComboBox>(main).Single(x => x.IsVisible && x.DataContext is Field f && f.Key == key);
        Check((string)Option("grade").SelectedValue == "Strenx700McD" &&
            (string)Option("delivery").SelectedValue == "Yes", "Closed list did not bind");
        Option("grade").SetCurrentValue(ComboBox.SelectedValueProperty, "Strenx700McE");
        Pump(main);
        Check(workspace.Evaluation.Values.Count == 0 && (string)Option("delivery").SelectedValue == "",
            "Changing material retained delivery confirmation");
        Option("delivery").SetCurrentValue(ComboBox.SelectedValueProperty, "Yes");
        Pump(main);
        Check(workspace.Evaluation.Values.First().Exact == "4,8 мм", "Confirmed table estimate missing");
        Capture(main, "radius");
        workspace.ActiveMethod = BendCalc.Calculations.WindingCalculation.Helix;
        workspace.LoadExample();
        Pump(main);
        var orbit = Children<OrbitView>(main).Single(v => v.IsVisible);
        var helix = workspace.Evaluation.Winding;
        Check(orbit.Scene != null && helix != null, "Missing 3D preview");
        orbit.Rotate(.2, .1);
        orbit.Zoom(2);
        Pump(main);
        Capture(main, "helix");
        orbit.Fit();
        Check(ReferenceEquals(helix, workspace.Evaluation.Winding), "Camera changed winding result");
        var curveReport = new ReportWindow(workspace.MethodSheet()) { ShowInTaskbar = false, ShowActivated = false };
        curveReport.Show(); Pump(curveReport);
        Check(Children<OrbitView>(curveReport).Any(v => v.IsVisible && v.Scene != null) &&
            !Children<Sketch>(curveReport).Any(v => v.IsVisible), "Winding report showed unrelated part");
        curveReport.Close();
        workspace.MethodFields[0].Text = "";
        Pump(main);
        Check(orbit.Scene == null && !orbit.IsVisible, "Failed calculation kept 3D preview");
        tabs.SelectedItem = main.FindName("SpatialTab");
        workspace.Spatial.Example();
        Pump(main);
        var tubePanel = Children<TubeView>(main).Single();
        var tubeSketch = Children<OrbitView>(tubePanel).Single();
        var tubeInput = (DataGrid)tubePanel.FindName("Links");
        Check(tubeInput.Items.Count == 5 && tubeSketch.IsVisible && tubeSketch.Scene?.Strokes.Count == 5,
            "Spatial path was not shown");
        var lengthInput = Children<TextBox>(tubeInput).First(x => x.DataContext is TubeRow { Id: "S1" });
        lengthInput.SetCurrentValue(TextBox.TextProperty, "25,5");
        Pump(main);
        Check(workspace.Spatial.Geometry?.TotalLengthMm is double length && Math.Abs(length - 40.5 - Math.PI * 10) < 1e-8,
            "Edited spatial length not reflected");
        Capture(main, "tube");
        lengthInput.SetCurrentValue(TextBox.TextProperty, "25,");
        Pump(main);
        Check(tubeSketch.Scene == null && !tubeSketch.IsVisible && workspace.Spatial.Map.Count == 0,
            "Invalid spatial row retained sketch");
        workspace.Undo(); Pump(main);
        Check(tubeSketch.Scene != null, "Undo did not restore spatial preview");
        tabs.SelectedItem = main.FindName("CutTab");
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
        tabs.SelectedItem = main.FindName("BlankTab");
        workspace.Blank.MaterialKey = "aurubis.cu-etp";
        Pump(main);
        Check(workspace.Blank.Result?.BlankMassKg > 0, "Density-driven mass missing");
        Capture(main, "blank");
        var report = new ReportWindow(workspace, false) { ShowInTaskbar = false, ShowActivated = false };
        report.Show(); Pump(report);
        Check(Children<TextBlock>(report).Any(t => t.Text.Contains("Геометрическая оценка")), "Report has no visible status");
        Check(Children<TextBox>(report).Count(t => !t.IsReadOnly) == 5, "Single report has no editable identity block");
        Capture(report, "report");
        report.Close();
        var dxfFixture = Directory.CreateTempSubdirectory("BendCalcTest-");
        try
        {
            var dxfName = Path.Combine(dxfFixture.FullName, "Скоба.dxf");
            workspace.ExportDxf(dxfName, false, false);
            var dx = new DxfWindow(workspace) { ShowInTaskbar = false, ShowActivated = false };
            dx.Show(); Pump(dx);
            var exchange = (DxfWorkspace)dx.DataContext;
            exchange.Open(dxfName);
            Pump(dx);
            Check(Children<DataGrid>(dx).Any(g => g.Items.Count == 5), "DXF inventory not bound");
            exchange.AddLayer("AXIS"); exchange.PathKey = "Axis";
            ((Button)dx.FindName("PreviewPath")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(dx);
            Check(exchange.CanConfirm && Children<DxfTraceSketch>(dx).Any(d => d.Rows.Count == 5 && d.IsVisible),
                "DXF direction preview missing");
            Capture(dx, "dxf");
            exchange.Reverse = true;
            Pump(dx);
            Check(!((Button)dx.FindName("ConfirmPath")).IsEnabled && Children<DxfTraceSketch>(dx).All(d => d.Rows.Count == 0),
                "DXF preview survived a selection change");
            dx.Close();
        }
        finally { dxfFixture.Delete(true); }
        workspace.NewDocument();
        workspace.Batch.Range("H", "40", "5", "3");
        tabs.SelectedItem = main.FindName("BatchTab");
        Pump(main);
        Check(Children<DataGrid>(main).Any(g => g.Items.Count == 3), "Batch grid not visible");
        Check(Children<Sketch>(main).Any(s => s.Drawing?.Model != null), "Missing selected row drawing");
        Capture(main, "batch");
        var rowReport = new ReportWindow(workspace, true) { ShowInTaskbar = false, ShowActivated = false };
        rowReport.Show(); Pump(rowReport);
        Check(Children<TextBox>(rowReport).Count(t => t.IsReadOnly) == 3, "Row report can silently replace its identity");
        rowReport.Close();
        var table = Children<DataGrid>(main).Single(g => g.Items.Count == 3);
        var row = workspace.Batch.Rows[1];
        table.SelectedItem = row;
        Pump(main);
        Check(ReferenceEquals(workspace.Batch.Selected, row), "Grid selection did not select calculation");
        var height = table.Columns.Single(c => c.Header?.ToString() == "H, мм");
        table.ScrollIntoView(row, height);
        table.CurrentCell = new DataGridCellInfo(row, height);
        Pump(main);
        Check(table.BeginEdit(), "Could not edit row H");
        Pump(main);
        var value = (TextBox)height.GetCellContent(row);
        value.SetCurrentValue(TextBox.TextProperty, "H / 0");
        Pump(main);
        Check(!row.IsValid && Children<Sketch>(main).All(s => s.Drawing?.Model == null), "Bad row retained another sketch");
        value.SetCurrentValue(TextBox.TextProperty, "5 cm");
        table.CommitEdit(DataGridEditingUnit.Cell, true);
        table.CommitEdit(DataGridEditingUnit.Row, true);
        Pump(main);
        Check(row.IsValid && row.Resolved["H"] == 50 && row.Raw("H") == "5 cm", "Unit expression in grid failed");
        var mapping = new BatchImportWindow(workspace.Batch, "B\tH\r\n90\t60") { ShowInTaskbar = false, ShowActivated = false };
        mapping.Show(); Pump(mapping);
        Check(mapping.Preview?.Valid == true && mapping.Preview.Count == 1, "Mapping did not initialize");
        Check(Children<ComboBox>(mapping).Count(c => c.DataContext is ColumnMap) == 2, "Missing mapping controls");
        Capture(mapping, "mapping");
        mapping.Close();
        Check(workspace.Batch.Rows.Count == 3, "Cancelled mapping modified project");
        workspace.SelectForm("GEO-T02");
        workspace.BeginBatch();
        Pump(main);
        Check(table.Items.Count == 1 && table.Columns.Any(c => c.Header?.ToString() == "alpha, °"),
            "Dynamic fields did not follow template");
        workspace.Undo(); Pump(main);
        Check(table.Items.Count == 3 && table.Columns.All(c => c.Header?.ToString() != "alpha, °"),
            "Undo did not restore table columns");
        workspace.Batch.MarkVisible(true);
        workspace.Batch.Bulk("$designation", "СР.04");
        Pump(main);
        Check(Children<Button>(main).Any(b => b.Content?.ToString() == "В раскрой…"), "No grouped transfer action");
        var plan = workspace.PrepareBatchTransfer();
        var preview = new BatchCutWindow(plan) { ShowInTaskbar = false, ShowActivated = false };
        preview.Show(); Pump(preview);
        Check(Children<DataGrid>(preview).Single().Items.Count == 3 &&
            !((Button)preview.FindName("Transfer")).IsEnabled, "Group review not bound");
        ((TextBox)preview.FindName("ManualMaterial")).SetCurrentValue(TextBox.TextProperty, "Ст3");
        ((TextBox)preview.FindName("ManualCondition")).SetCurrentValue(TextBox.TextProperty, "ГК");
        Pump(preview);
        ((CheckBox)preview.FindName("CheckPlan")).SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Pump(preview);
        Check(plan.CanApply && ((Button)preview.FindName("Transfer")).IsEnabled, "Group approval did not bind");
        Capture(preview, "batch-to-cut");
        preview.Close();
        Check(workspace.Cutting.Demands.Count == 0, "Closing preview changed order");
        plan.Apply();
        tabs.SelectedItem = main.FindName("CutTab");
        Pump(main);
        var orders = Children<DataGrid>(main).Single(t => t.Name == "Orders");
        orders.SelectedIndex = 0;
        orders.CurrentCell = new DataGridCellInfo(orders.Items[0], orders.Columns[0]);
        Pump(main);
        Check(orders.Items.Count == 3 && !orders.BeginEdit(), "Managed demand editable");
        workspace.Batch.Rows[0].Quantity = "3"; Pump(main);
        Check(workspace.Cutting.HasStaleSources && Children<Button>(main).Any(b =>
            b.Content?.ToString() == "Рассчитать" && !b.IsEnabled), "Stale order can still run");
        Capture(main, "cut-obsolete");
        var help = new HelpWindow("BC-005") { ShowInTaskbar = false, ShowActivated = false };
        help.Show();
        Pump(help);
        Check(Children<TextBox>(help).Any(b => b.Text == "BC-005"), "Help did not open at diagnostic");
        Capture(help, "help");
        help.Close();
        OnboardingWindowChecks(main);
        ContextHelpChecks(main);
        VisualHelpChecks(main);
        workspace.NewDocument();
        tabs.SelectedItem = main.FindName("GeometryTab");
        Pump(main);
        Measure(main, sketch, result, firstFrame);
        workspace.NewDocument();
        main.Close();
        app.Shutdown();
        source.Listeners.Remove(listener);
        listener.Flush();
        Check(string.IsNullOrWhiteSpace(trace.ToString()), "Binding errors: " + trace);
        Console.WriteLine($"PASS Desktop WPF: {checks} checks; {Environment.OSVersion}; STA.");
    }

    static RenderTargetBitmap Target(Sketch sketch)
    {
        var dpi = VisualTreeHelper.GetDpi(sketch);
        return new((int)Math.Ceiling(sketch.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(sketch.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
    }

    // TEST-NF-08: deterministic workload, no timing threshold. Offscreen WPF render, not display latency.
    static void Measure(Window main, Sketch sketch, TextBlock result, double firstFrame)
    {
        var input = Children<TextBox>(main).First(x => x.DataContext is Field { Key: "H" });
        var target = Target(sketch);
        Console.WriteLine(FormattableString.Invariant($"INFO NF-08 {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}; .NET {Environment.Version}; logical CPUs {Environment.ProcessorCount}; GC available MiB {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 20}; target {target.PixelWidth}x{target.PixelHeight} @ {target.DpiX:F1} dpi; Main to first offscreen sketch (excluding process launch) {firstFrame:F3} ms"));
        var frames = new double[100];
        for (int i = -5; i < frames.Length; ++i)
        {
            bool taller = (i & 1) != 0;
            long start = Stopwatch.GetTimestamp();
            input.SetCurrentValue(TextBox.TextProperty, taller ? "51" : "50");
            Pump(main);
            target.Render(sketch);
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Check(sketch.VisibleDimensions > 0 && sketch.Drawing?.Model is { } m &&
                Math.Abs(m.Length - ((taller ? 182 : 180) + 6 * Math.PI)) < 1e-9 &&
                result.Text == (taller ? "200,8496 мм" : "198,8496 мм"), "Stale frame during NF-08");
            if (i >= 0) frames[i] = elapsed;
        }
        Report("GEO-T03 edit through offscreen render; 5 warmups", frames);

        var groups = new double[20];
        for (int i = 0; i < groups.Length; ++i)
        {
            var batch = new Workspace().Batch;
            long start = Stopwatch.GetTimestamp();
            batch.Range("H", "40", "0,25", "1000");
            groups[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Check(batch.Rows.Count == 1000 && batch.Rows.Select((row, index) => row.IsValid &&
                row.Drawing.Model is { } m && Math.Abs(m.Length - (160 + index * .5 + 6 * Math.PI)) < 1e-9).All(ok => ok),
                "Incorrect rows during NF-08");
        }
        Report("GEO-T03 group (1000/1000 correct each; no UI/export)", groups);
    }

    static void Report(string label, double[] times)
    {
        var sorted = times.Order().ToArray();
        int n = times.Length;
        double median = (sorted[(n - 1) / 2] + sorted[n / 2]) / 2;
        Console.WriteLine(FormattableString.Invariant($"INFO NF-08 {label}: n={n}, ms min={sorted[0]:F3} median={median:F3} p95={sorted[(int)Math.Ceiling(n * .95) - 1]:F3} max={sorted[^1]:F3}"));
        Console.WriteLine("INFO NF-08 ms: " + string.Join(" ", times.Select(x => x.ToString("F3", CultureInfo.InvariantCulture))));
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
