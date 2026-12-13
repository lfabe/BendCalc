using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using Microsoft.Win32;

namespace BendCalc.Desktop;

public partial class BatchPane : UserControl
{
    private Workspace Workspace => (Workspace)DataContext;
    private BatchWorkspace Batch => Workspace.Batch;
    private Window ParentWindow => Window.GetWindow(this);
    private BatchWorkspace? observed;
    private string? layout;
    private bool synchronizing, queued;

    public event Action? Transferred;
    public BatchPane() => InitializeComponent();

    private void Transfer(object sender, RoutedEventArgs e) => Execute(() =>
    {
        if (!GridRows.CommitEdit(DataGridEditingUnit.Cell, true) || !GridRows.CommitEdit(DataGridEditingUnit.Row, true))
        {
            Error("Завершите редактирование ячейки."); return;
        }
        if (Batch.CheckedVisible == 0)
        {
            Error($"Отметьте видимые строки флажками. Скрытых отметок: {Batch.HiddenChecked}."); return;
        }
        if (new BatchCutWindow(Workspace.PrepareBatchTransfer()) { Owner = ParentWindow }.ShowDialog() == true)
            Transferred?.Invoke();
    });

    private void Connect(object sender, RoutedEventArgs e)
    {
        if (observed != null) observed.PropertyChanged -= Updated;
        observed = Batch;
        observed.PropertyChanged += Updated;
        Synchronize();
    }

    private void Disconnect(object sender, RoutedEventArgs e)
    {
        if (observed != null) observed.PropertyChanged -= Updated;
        observed = null;
    }
    private void Updated(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (null or "" or nameof(BatchWorkspace.Visible) or nameof(BatchWorkspace.Selected)) || queued)
            return;
        // Wait until an editing binding has finished before replacing its collection.
        queued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
        {
            queued = false;
            if (observed != null) Synchronize();
        });
    }
    private void Synchronize()
    {
        synchronizing = true;
        try
        {
            string signature = string.Join("|", Batch.Columns.Select(c => c.Header));
            if (signature != layout)
            {
                layout = signature;
                GridRows.ItemsSource = null;
                GridRows.FrozenColumnCount = 0;
                while (GridRows.Columns.Count > 1) GridRows.Columns.RemoveAt(GridRows.Columns.Count - 1);
                void Text(string name, string path, int width, bool readOnly = false, string? cell = null)
                {
                    var column = new EntryColumn(cell)
                    {
                        Header = name, Width = width, IsReadOnly = readOnly,
                        Binding = new Binding(path)
                        {
                            Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                        }
                    };
                    GridRows.Columns.Add(column);
                }
                Text("Обозначение", nameof(BatchRow.Designation), 138);
                Text("Исполнение", nameof(BatchRow.Number), 108);
                Text("Шт.", nameof(BatchRow.Quantity), 60);
                int i = 0;
                foreach (var col in Batch.Columns)
                {
                    var cell = $"Cells[{i++}]";
                    Text(col.Header, cell + ".Text", 105, cell: cell);
                }
                Text("Статус", nameof(BatchRow.Status), 120, true);
                Text("Заготовка, мм", nameof(BatchRow.Length), 130, true);
                Text("Масса, кг", nameof(BatchRow.Mass), 120, true);
                Text("Наименование", nameof(BatchRow.Name), 184);
                Text("Примечание", nameof(BatchRow.Note), 220);
                GridRows.FrozenColumnCount = 2;
            }
            bool reset = !ReferenceEquals(GridRows.ItemsSource, Batch.Visible);
            if (reset) GridRows.ItemsSource = Batch.Visible;
            if (!ReferenceEquals(GridRows.SelectedItem, Batch.Selected)) GridRows.SelectedItem = Batch.Selected;
            if (reset && Batch.Selected != null) GridRows.ScrollIntoView(Batch.Selected);
            NoRow.Visibility = Batch.HasSelection ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { synchronizing = false; }
    }

    private sealed class EntryColumn(string? cell) : DataGridTextColumn
    {
        protected override FrameworkElement GenerateElement(DataGridCell host, object data)
        {
            var text = (TextBlock)base.GenerateElement(host, data);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(6, 0, 4, 0);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            if (cell != null)
            {
                text.SetBinding(TextBlock.TextProperty, new Binding(cell + ".Display"));
                text.SetBinding(ToolTipProperty, new Binding(cell + ".Origin"));
            }
            else text.SetBinding(ToolTipProperty, new Binding("Text") { Source = text });
            return text;
        }
        protected override FrameworkElement GenerateEditingElement(DataGridCell host, object data)
        {
            var text = (TextBox)base.GenerateEditingElement(host, data);
            text.MaxLength = 512;
            text.IsUndoEnabled = false;
            text.VerticalContentAlignment = VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetName(text, Header.ToString() ?? "");
            return text;
        }
    }

    private void RowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!synchronizing && observed != null && GridRows.SelectedItem is BatchRow row) Batch.Selected = row;
    }

    private void GridKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (Batch.CanAdd) Paste(sender, e);
        }
        else if (e.Key == Key.Insert && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (Batch.CanAdd) Add(sender, e);
        }
    }
    private bool Ask(string text) => MessageBox.Show(ParentWindow, text, "Исполнения",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private bool ReplaceAllowed() => !Batch.HasRows || Ask(
        $"Заменить текущую ведомость? Удалятся все {Batch.Rows.Count} строк, включая скрытые. Сохранённые виды и схемы останутся.");
    private void Error(string text) => MessageBox.Show(ParentWindow, text, "Исполнения",
        MessageBoxButton.OK, MessageBoxImage.Warning);
    private void Execute(Action action)
    {
        try { action(); }
        catch (Exception error) when (BatchImportWindow.IsFileProblem(error)) { Error(error.Message); }
    }

    private void Start(object sender, RoutedEventArgs e) => Execute(() =>
    {
        if (ReplaceAllowed() && !Workspace.BeginBatch())
            Error("Нужна действительная заготовка по шаблону каталога без одиночной технологической поправки.");
    });
    private void Add(object sender, RoutedEventArgs e) => Execute(Batch.Add);
    private void Duplicate(object sender, RoutedEventArgs e) => Execute(Batch.Duplicate);
    private void Remove(object sender, RoutedEventArgs e)
    {
        if (Batch.Selected is { } row && Ask("Удалить исполнение?\n" + row.Summary)) Batch.DeleteSelected();
    }
    private void Reset(object sender, RoutedEventArgs e) => Batch.Filter("", "all");
    private void Filter(object sender, RoutedEventArgs e) => Execute(() =>
        Batch.Filter(Search.Text, StatusFilter.SelectedValue as string ?? "all"));
    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Filter(sender, e);
        e.Handled = true;
    }
    private void Generate(object sender, RoutedEventArgs e) => Execute(() =>
        Batch.Range(RangeColumn.SelectedValue as string ?? "", Initial.Text, Delta.Text, Total.Text));
    private void Mark(object sender, RoutedEventArgs e) => Batch.MarkVisible(true);
    private void Unmark(object sender, RoutedEventArgs e) => Batch.MarkVisible(false);
    private void ReplaceMarked(object sender, RoutedEventArgs e) => Execute(() =>
    {
        if (BulkColumn.SelectedItem is not Choice choice) { Error("Сначала выберите поле для замены."); return; }
        if (Batch.CheckedVisible == 0) { Error("Отметьте строки в первом столбце."); return; }
        var change = Replacement.Text == "" ? "Очистить" : $"Задать «{Replacement.Text}»";
        if (Ask($"{change} в поле «{choice.Name}»?\nИзменится строк: {Batch.CheckedVisible}. Скрытые строки не изменятся."))
            Batch.Bulk(choice.Key, Replacement.Text);
    });
    private void SaveView(object sender, RoutedEventArgs e) => Execute(() =>
    {
        Batch.SaveView(ViewName.Text);
        SavedViews.SelectedValue = ViewName.Text.Trim();
        ViewName.Clear();
    });
    private void ApplyView(object sender, RoutedEventArgs e) => Execute(() =>
        Batch.ApplyView(SavedViews.SelectedValue as string ?? ""));
    private void SaveScheme(object sender, RoutedEventArgs e) => Execute(() =>
    {
        Batch.SavePattern(PatternName.Text);
        SavedPatterns.SelectedItem = PatternName.Text.Trim();
        PatternName.Clear();
    });
    private void OpenScheme(object sender, RoutedEventArgs e) => Execute(() =>
    {
        if (SavedPatterns.SelectedItem is not string name) { Error("Выберите сохранённую схему."); return; }
        if (ReplaceAllowed()) Batch.ApplyPattern(name);
    });
    private void Paste(object sender, RoutedEventArgs e) => Execute(() =>
        Preview(new BatchImportWindow(Batch, Clipboard.GetText(TextDataFormat.UnicodeText))));
    private void OpenBook(object sender, RoutedEventArgs e) => Execute(() =>
    {
        var dialog = new OpenFileDialog { Filter = "Книга Excel (*.xlsx)|*.xlsx", CheckFileExists = true };
        if (dialog.ShowDialog(ParentWindow) != true) return;
        Preview(new BatchImportWindow(Batch, dialog.FileName, XlsxExchange.ReadSheetNames(dialog.FileName)));
    });
    private void Preview(BatchImportWindow window)
    {
        window.Owner = ParentWindow;
        if (window.ShowDialog() == true && window.Preview is { Valid: true } preview) Batch.Append(preview);
    }
    private void ReportRow(object sender, RoutedEventArgs e) => ReportWindow.OpenFor(ParentWindow, Workspace, true);
    private void ToCsv(object sender, RoutedEventArgs e) => Save("csv", "CSV UTF-8, разделитель — запятая", Batch.WriteCsv);
    private void ToBook(object sender, RoutedEventArgs e) => Save("xlsx", "Книга Excel", Batch.WriteBook);
    private void Save(string extension, string format, Action<string> write) => Execute(() =>
    {
        var dialog = new SaveFileDialog
        {
            DefaultExt = "." + extension, AddExtension = true, OverwritePrompt = false,
            FileName = "Исполнения", Filter = $"{format} (*.{extension})|*.{extension}",
            Title = $"Экспорт всех строк: {Batch.Rows.Count}, в том числе скрытых: {Batch.Rows.Count - Batch.Visible.Count}"
        };
        if (dialog.ShowDialog(ParentWindow) != true) return;
        if (File.Exists(dialog.FileName)) { Error("Файл уже существует. Укажите новое имя."); return; }
        write(dialog.FileName);
    });
}
