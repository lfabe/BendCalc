using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BendCalc.Desktop.Presentation;
using Microsoft.Win32;

namespace BendCalc.Desktop;

public partial class TubeView : UserControl
{
    public TubeView() => InitializeComponent();
    private TubeWorkspace Model => (TubeWorkspace)DataContext;
    private Window Host => Window.GetWindow(this);
    private bool Ask(string question) =>
        MessageBox.Show(Host, question, "Пространственная труба", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private void ClearInput(object sender, RoutedEventArgs e)
    {
        if (!Ask("Очистить участки, сечение, свойства материала и реквизиты расчёта трубы?")) return;
        Model.Clear();
        InputTabs.SelectedItem = Segments;
    }
    private void ShowExample(object sender, RoutedEventArgs e)
    {
        if (!Ask("Заменить текущие параметры трубы демонстрационным примером?")) return;
        Model.Example();
        InputTabs.SelectedItem = Segments;
        Outputs.SelectedItem = BendMap;
    }
    private void ApplyMaterial(object sender, RoutedEventArgs e)
    {
        if (Ask($"Подтвердить введённые свойства материала для сечения {Model.SectionNote}? Это не утверждение профиля."))
            Model.ConfirmMaterial();
    }
    private void Select(int index)
    {
        if (Model.Rows.Count == 0) return;
        var row = Model.Rows[Math.Clamp(index, 0, Model.Rows.Count - 1)];
        Links.SelectedItem = row;
        Links.ScrollIntoView(row);
    }
    private void Insert(bool bend)
    {
        int index = Links.SelectedIndex;
        Model.Add(bend, Links.SelectedItem as TubeRow);
        Select(index < 0 ? Model.Rows.Count - 1 : index + 1);
    }
    private void AddLine(object sender, RoutedEventArgs e) => Insert(false);
    private void AddBend(object sender, RoutedEventArgs e) => Insert(true);
    private void Manipulate(Action<TubeRow> action, int shift)
    {
        if (Links.SelectedItem is not TubeRow current)
        {
            if (Model.Rows.Count > 0) Select(0);
            Links.Focus();
            return;
        }
        int index = Links.SelectedIndex;
        action(current);
        Select(index + shift);
    }
    private void Clone(object sender, RoutedEventArgs e) => Manipulate(Model.Duplicate, 1);
    private void GoUp(object sender, RoutedEventArgs e) => Manipulate(row => Model.Move(row, -1), -1);
    private void GoDown(object sender, RoutedEventArgs e) => Manipulate(row => Model.Move(row, 1), 1);
    private void Delete(object sender, RoutedEventArgs e) => Manipulate(Model.Remove, 0);
    private void InputFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: TubeRow row }) Links.SelectedItem = row;
    }
    private void InputSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Orbit != null && Links.SelectedItem is TubeRow row) Orbit.Highlight = row.Id;
    }
    private void MapSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Orbit != null && Map.SelectedItem is TubeMapRow row) Orbit.Highlight = row.Id;
    }
    private void Sheet(object sender, RoutedEventArgs e) => ReportWindow.OpenFor(Host, Model.Sheet);
    private void Guide(object sender, RoutedEventArgs e) => new HelpWindow("Труба 3D") { Owner = Host }.Show();
    private void SaveCsv(object sender, RoutedEventArgs e) => Export(false);
    private void SaveBook(object sender, RoutedEventArgs e) => Export(true);
    private void Export(bool book)
    {
        var target = new SaveFileDialog
        {
            FileName = "Карта гибки", DefaultExt = book ? ".xlsx" : ".csv", AddExtension = true,
            Filter = book ? "Книга Excel (*.xlsx)|*.xlsx" : "Таблица CSV (*.csv)|*.csv", OverwritePrompt = false
        };
        if (target.ShowDialog(Host) != true) return;
        try
        {
            if (File.Exists(target.FileName)) throw new IOException("Файл уже существует. Выберите новое имя.");
            Model.ExportMap(target.FileName, book);
            MessageBox.Show(Host, "Карта сохранена: " + target.FileName, "Карта гибки");
        }
        catch (Exception ex) when (BatchImportWindow.IsFileProblem(ex))
        { MessageBox.Show(Host, ex.Message, "Карта не сохранена", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
