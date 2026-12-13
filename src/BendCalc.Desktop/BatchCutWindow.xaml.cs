using System.Windows;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

public partial class BatchCutWindow : Window
{
    public BatchCutWindow(BatchCutTransfer model)
    {
        InitializeComponent();
        DataContext = model;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        try
        {
            ((BatchCutTransfer)DataContext).Apply();
            DialogResult = true;
        }
        catch (Exception error) when (BatchImportWindow.IsFileProblem(error))
        {
            MessageBox.Show(this, error.Message, "Перенос не выполнен", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
