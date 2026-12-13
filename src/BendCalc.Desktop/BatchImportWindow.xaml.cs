using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop;

public partial class BatchImportWindow : Window
{
    private readonly BatchWorkspace owner;
    private readonly string? book;
    private XlsxTable? table;
    private CancellationTokenSource? loading;
    public BatchPreview? Preview => DataContext as BatchPreview;

    public BatchImportWindow(BatchWorkspace batch, string clipboard)
    {
        owner = batch;
        InitializeComponent();
        Prepare();
        SourceInfo.Text = "Из буфера обмена · " + batch.Heading;
        table = TabSeparated.Parse(clipboard);
        Rebuild();
    }
    public BatchImportWindow(BatchWorkspace batch, string path, IReadOnlyList<string> sheets)
    {
        owner = batch;
        book = path;
        InitializeComponent();
        Prepare();
        Sheets.Visibility = Visibility.Visible;
        SourceInfo.Text = Path.GetFileName(path) + " · " + batch.Heading;
        SheetList.ItemsSource = sheets;
        Problem.Text = "Выберите лист и нажмите «Прочитать лист».";
    }
    private void Prepare()
    {
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        Closed += (_, _) => loading?.Cancel();
    }

    private void SheetChanged(object sender, SelectionChangedEventArgs e)
    {
        DataContext = null;
        table = null;
        Problem.Text = "";
        Read.IsEnabled = SheetList.SelectedItem != null;
    }
    private async void LoadSheet(object sender, RoutedEventArgs e)
    {
        if (book == null || SheetList.SelectedItem is not string name || loading != null) return;
        using var cancel = new CancellationTokenSource();
        loading = cancel;
        Sheets.IsEnabled = false;
        DataContext = null;
        table = null;
        Problem.Text = "Чтение листа…";
        try
        {
            var loaded = await Task.Run(() => XlsxExchange.Read(book, name, cancel.Token));
            if (cancel.IsCancellationRequested) return;
            table = loaded;
            Rebuild();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error) when (IsFileProblem(error)) { Problem.Text = error.Message; }
        finally
        {
            Sheets.IsEnabled = true;
            loading = null;
        }
    }
    internal static bool IsFileProblem(Exception error) =>
        error is IOException or InvalidDataException or FormatException or ArgumentException or UnauthorizedAccessException
            or InvalidOperationException or XmlException or OverflowException or NotSupportedException or ExternalException;
    private void HeaderChanged(object sender, RoutedEventArgs e) => Rebuild();
    private void Rebuild()
    {
        DataContext = null;
        Problem.Text = "";
        if (table == null) return;
        try
        {
            var preview = owner.PreviewSheet(table, Headers.IsChecked == true);
            if (preview.Count + owner.Rows.Count > BatchWorkspace.MaximumRows)
                throw new FormatException($"Не помещается в ведомость: осталось {BatchWorkspace.MaximumRows - owner.Rows.Count} строк.");
            DataContext = preview;
        }
        catch (Exception error) when (IsFileProblem(error)) { Problem.Text = error.Message; }
    }
    private void Accept(object sender, RoutedEventArgs e)
    {
        if (Preview is not { Valid: true } preview) return;
        int warnings = preview.Map.Count(c => c.Warning.Length != 0);
        if (warnings > 0 && MessageBox.Show(this,
                $"Столбцов с непереносимыми данными: {warnings}. Они будут пропущены целиком. Добавить остальные данные?",
                "Проверка импорта", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        DialogResult = true;
    }
}
