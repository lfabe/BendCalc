using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;
using BendCalc.Optimization;

namespace BendCalc.Desktop;

public partial class CuttingView : UserControl
{
    private CuttingWorkspace Job => (CuttingWorkspace)DataContext;
    public CuttingView() => InitializeComponent();
    private async void SolveClick(object sender, RoutedEventArgs e)
    {
        Orders.CommitEdit(DataGridEditingUnit.Cell, true);
        Inventory.CommitEdit(DataGridEditingUnit.Cell, true);
        await Job.CalculateAsync();
    }
    private void CancelClick(object sender, RoutedEventArgs e) => Job.Cancel();
    private bool Replace() => !Job.HasData || MessageBox.Show(Window.GetWindow(this),
        "Заменить текущую потребность и склад? Изменение можно отменить.", "Раскрой",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private void ClearClick(object sender, RoutedEventArgs e) { if (Replace()) Job.Clear(); }
    private void ExampleClick(object sender, RoutedEventArgs e) { if (Replace()) Job.LoadExample(); }
    private void AddDemand(object sender, RoutedEventArgs e) { Job.AddDemand(); EditLast(Orders); }
    private void AddStock(object sender, RoutedEventArgs e) { Job.AddStock(); EditLast(Inventory); }
    private void DropDemand(object sender, RoutedEventArgs e) => Job.RemoveDemand(Orders.SelectedIndex);
    private void DropStock(object sender, RoutedEventArgs e) => Job.RemoveStock(Inventory.SelectedIndex);
    private static void EditLast(DataGrid table)
    {
        if (table.Items.Count == 0) return;
        var row = table.Items[table.Items.Count - 1];
        table.SelectedItem = row;
        table.CurrentCell = new DataGridCellInfo(row, table.Columns[0]);
        table.ScrollIntoView(row, table.Columns[0]);
        table.Focus();
        table.BeginEdit();
    }
}

/// <summary>Proportional key to the exact textual balance. Never used as solver input.</summary>
public sealed class CutStrip : FrameworkElement
{
    public static readonly DependencyProperty BarProperty = DependencyProperty.Register(nameof(Bar), typeof(CutBar),
        typeof(CutStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public CutBar? Bar { get => (CutBar?)GetValue(BarProperty); set => SetValue(BarProperty, value); }

    public CutStrip() => ToolTip = "Синие — детали, серый — торцы, оранжевый — пропил, зелёный — возврат, красный — обрезь.";
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Bar is not { } bar || bar.Stock.LengthMm <= 0) return;
        decimal marker = 0;
        void Block(decimal mm, Brush brush)
        {
            if (mm <= 0) return;
            double left = (double)(marker / bar.Stock.LengthMm) * ActualWidth;
            marker += mm;
            double right = (double)(marker / bar.Stock.LengthMm) * ActualWidth;
            dc.DrawRectangle(brush, null, new Rect(left, 0, Math.Max(0, right - left), ActualHeight));
        }
        Block(bar.Stock.StartTrimMm, Brushes.SlateGray);
        for (int i = 0; i < bar.Pieces.Count; i++)
        {
            Block(bar.Pieces[i].LengthMm, i % 2 == 0 ? Brushes.SteelBlue : Brushes.CadetBlue);
            if (i < bar.SeparationCuts) Block(bar.KerfMm, Brushes.DarkOrange);
        }
        Block(bar.ReusableMm, Brushes.SeaGreen);
        Block(bar.WasteTailMm, Brushes.IndianRed);
        Block(bar.Stock.EndTrimMm, Brushes.SlateGray);
    }
}
