using System.IO;
using System.Windows;
using System.Windows.Input;
using BendCalc.Desktop.Presentation;
using Microsoft.Win32;

namespace BendCalc.Desktop;

public partial class DxfWindow : Window
{
    private const string Filter = "Чертёж DXF (*.dxf)|*.dxf";
    private readonly Workspace workspace;
    private readonly DxfWorkspace editor;

    public DxfWindow(Workspace source, bool check = false)
    {
        workspace = source;
        editor = source.CreateDxf();
        InitializeComponent();
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        SourceTab.DataContext = ExportTab.DataContext = source;
        DataContext = editor;
        if (check && source.HasDxf)
        {
            source.RecheckDxf();
            Modes.SelectedItem = SourceTab;
        }
    }

    private void Attempt(Action action)
    {
        try { action(); }
        catch (Exception ex) when (BatchImportWindow.IsFileProblem(ex))
        {
            MessageBox.Show(this, ex.Message, "Обмен DXF", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private void WithFile(string title, Action<string> use) => Attempt(() =>
    {
        var dialog = new OpenFileDialog { Title = title, Filter = Filter, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) use(dialog.FileName);
    });
    private void LoadFile(object sender, RoutedEventArgs e) => WithFile("Открыть ASCII DXF", file =>
    {
        Steps.SelectedItem = ModelTab;
        editor.Open(file);
    });
    private void SaveFile(object sender, RoutedEventArgs e) => Attempt(() =>
    {
        Saved.Text = "";
        var dialog = new SaveFileDialog
        {
            Title = "Экспортировать геометрию", FileName = "Деталь", AddExtension = true,
            DefaultExt = ".dxf", Filter = Filter, OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (File.Exists(dialog.FileName)) throw new IOException("Файл уже существует. Выберите новое имя.");
        workspace.ExportDxf(dialog.FileName, Contour.IsChecked == true, Radii.IsChecked == true);
        Saved.Text = "Экспорт выполнен: " + dialog.FileName;
    });
    private void CompareClick(object sender, RoutedEventArgs e) =>
        WithFile("Сверить контрольную сумму источника", file => workspace.VerifyDxf(file));
    private void RepeatClick(object sender, RoutedEventArgs e) => Attempt(workspace.RecheckDxf);
    private void ClearSelection(object sender, RoutedEventArgs e) => editor.ClearSelection();
    private void LayerClick(object sender, RoutedEventArgs e)
    {
        if (Layer.SelectedItem is string layer) editor.AddLayer(layer);
        else { Layer.Focus(); Layer.IsDropDownOpen = true; }
    }
    private void AddRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DxfObjectRow row }) row.Add();
    }
    private void ReviewClick(object sender, RoutedEventArgs e) => Attempt(() =>
    {
        Steps.SelectedItem = editor.Preview() ? TraceTab : ModelTab;
    });
    private void ApplyClick(object sender, RoutedEventArgs e) => Attempt(() =>
    {
        if (editor.CanConfirm && MessageBox.Show(this, editor.ConfirmationText, "Импортировать цепочку?",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes &&
            workspace.ApplyDxf(editor)) DialogResult = true;
    });
    private void HelpClick(object sender, RoutedEventArgs e) => new HelpWindow("DXF") { Owner = this }.Show();
    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F1) return;
        HelpClick(sender, e);
        e.Handled = true;
    }
}
