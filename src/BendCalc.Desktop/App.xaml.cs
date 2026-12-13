using System.Globalization;
using System.Windows;
using System.Windows.Data;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;

namespace BendCalc.Desktop;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (MainWindow != null) return;
        var window = new MainWindow();
        MainWindow = window;
        void OfferOnce(object? sender, EventArgs args)
        {
            window.ContentRendered -= OfferOnce;
            OnboardingWindow.OfferFirstRun(window);
        }
        window.ContentRendered += OfferOnce;
        window.Show();
    }
}

public sealed class PreviewConverter : IValueConverter
{
    private readonly Dictionary<string, Drawing> previews = [];
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not TemplateInfo form) return DependencyProperty.UnsetValue;
        if (previews.TryGetValue(form.Id, out var preview)) return preview;
        var layout = form.Layouts[0];
        var result = new GeometryBuilder().Build(new TemplateRequest(form.Id, form.Defaults, Section.Round(6),
            layout.Basis, layout.Variant, form.Version));
        return previews[form.Id] = new Drawing(result.IsValid ? result.Model : null, [], []);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
