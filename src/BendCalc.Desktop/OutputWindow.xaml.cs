using System.Windows;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

public partial class OutputWindow : Window
{
    private readonly OutputPreferences draft;

    public OutputWindow(OutputPreferences draft)
    {
        InitializeComponent();
        DataContext = this.draft = draft;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += (_, _) => LengthChoice.Focus();
    }

    private void ResetClick(object sender, RoutedEventArgs e) => draft.Reset();
    private void ApplyClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
