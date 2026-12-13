using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BendCalc.Desktop;
using BendCalc.Desktop.Coordinates;
using BendCalc.Desktop.Profiles;
using BendCalc.Desktop.Sheet;
using BendCalc.Desktop.Presentation;

static class Program
{
    [STAThread]
    static void Main()
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows STA required.");
        using var trace=new StringWriter();
        using var listener=new TextWriterTraceListener(trace);
        PresentationTraceSources.DataBindingSource.Switch.Level=SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        var app=new App { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        using var context=new UiScope(app);
        var sheet=context.Open(new SheetWindow());
        Click(sheet,"Посчитать развёртку");
        Check(sheet.FindName("DxfButton") is Button { IsEnabled:true },"Valid sheet lost DXF action.");
        Check(sheet.FindName("Values") is ListBox data&&data.Items.Cast<string>().Any(x=>x.Contains("96,398229",StringComparison.Ordinal)),
            "Sheet did not present the independent reference length.");
        Check(sheet.FindName("Strip") is FlatStripPreview { ActualWidth:>100,ActualHeight:>20,Result:not null },
            "Valid flat preview not laid out.");
        sheet.Close();
        OutputUnits.Choose(new(DecimalPlaces:6));
        var coordinates=context.Open(new CoordinateWindow());
        Click(coordinates,"Построить по координатам");
        Check(Children<TextBlock>(coordinates).Any(t=>t.Text.Contains("198,849556",StringComparison.Ordinal)),
            "Coordinate reference length was not rendered.");
        Check(Children<Sketch>(coordinates).Any(s=>s.Drawing?.Model?.Segments.Count==6&&s.IsVisible),
            "Mirrored axis was not drawn.");
        Click(coordinates,"Рассчитать шаблон с исполнением");
        Check(Children<TextBlock>(coordinates).Any(t=>t.Text.Contains("198,849556",StringComparison.Ordinal)),
            "Template execution diverges from the sample.");
        coordinates.Close();
        OutputUnits.Choose(OutputFormat.Default);
        var archive=Directory.CreateTempSubdirectory("BendCalc-QA-Profiles-");
        try
        {
            var profiles=context.Open(new ProfileWindow(archive.FullName));
            Check(profiles.FindName("Versions") is ListBox { IsLoaded:true,Items.Count:0 },"New synthetic version catalog did not load.");
            Click(profiles,"Рассчитать образцы");
            Check(profiles.FindName("Status") is TextBlock t&&t.Text.Contains("Добавьте образец",StringComparison.Ordinal),
                "Empty sample did not provide corrective guidance.");
            profiles.Close();
        }
        finally { archive.Delete(recursive:true); }
        listener.Flush();
        Check(trace.ToString().Length==0,"WPF binding errors: "+trace);
        Console.WriteLine("PASS: Windows STA sheet, coordinate and profile workspaces render and run.");
    }

    private static void Check(bool b,string message) { if(!b)throw new Exception(message); }
    private static void Click(Window window,string title)
    {
        var b=Children<Button>(window).Single(e=>Equals(e.Content,title));
        Check(b.IsEnabled,"Button disabled: "+title);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        Pump(window);
    }

    private static IEnumerable<T> Children<T>(DependencyObject node) where T:DependencyObject
    {
        if(node is T value)yield return value;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            foreach(var current in Children<T>(VisualTreeHelper.GetChild(node,i)))yield return current;
    }

    private static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(static()=>{},DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private sealed class UiScope(App app):IDisposable
    {
        public T Open<T>(T window) where T:Window
        {
            window.ShowActivated=false;window.ShowInTaskbar=false;
            window.Width=Math.Min(1000,SystemParameters.WorkArea.Width);
            window.Height=Math.Min(720,SystemParameters.WorkArea.Height);
            window.Show();Pump(window);return window;
        }
        public void Dispose()
        {
            PresentationTraceSources.DataBindingSource.Switch.Level=SourceLevels.Off;
            app.Shutdown();
        }
    }
}
