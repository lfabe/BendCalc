using System.Windows;
using System.Windows.Controls;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

public partial class BlankView : UserControl
{
    private Workspace Workspace => (Workspace)DataContext;
    private BlankWorkspace Blank => Workspace.Blank;
    public event Action? Transferred;
    public BlankView() => InitializeComponent();

    private bool Ask(string text) => MessageBox.Show(Window.GetWindow(this), text,
        "Заготовка", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private void Reset(object sender, RoutedEventArgs e)
    {
        if (Ask("Удалить текущие припуски, материал и поправку? Геометрия и уже перенесённые снимки сохранятся."))
            Blank.Reset();
    }
    private void AddAllowance(object sender, RoutedEventArgs e)
    {
        Blank.AddAllowance();
        if (Rows.Items.Count == 0) return;
        var item = Rows.Items[Rows.Items.Count - 1];
        Rows.SelectedItem = item;
        Rows.CurrentCell = new(item, Rows.Columns[0]);
        Rows.ScrollIntoView(item, Rows.Columns[0]);
        Rows.Focus();
        Rows.BeginEdit();
    }
    private void RemoveAllowance(object sender, RoutedEventArgs e) => Blank.RemoveAllowance(Rows.SelectedIndex);
    private void CopyMaterial(object sender, RoutedEventArgs e)
    {
        if (Ask("Создать собственную редактируемую копию? Она заменит текущую пользовательскую запись в проекте."))
            Blank.CopyPublished();
    }
    private void ConfirmCorrection(object sender, RoutedEventArgs e)
    {
        if (Ask($"Подтверждаете, что источник поправки относится к текущим условиям?\n" +
            $"{Workspace.FormName} · {Blank.SectionDescription} мм · длина по оси {Blank.Axis}"))
            Blank.ConfirmCorrection();
    }
    private void ConfirmWeight(object sender, RoutedEventArgs e)
    {
        if (Ask($"Погонная масса соответствует сечению «{Blank.SectionDescription} мм»?"))
            Blank.ConfirmLinearSection();
    }
    private void ReportPart(object sender, RoutedEventArgs e) => ReportWindow.OpenFor(Window.GetWindow(this), Workspace, false);
    private void Transfer(object sender, RoutedEventArgs e)
    {
        if (Workspace.Cutting.IsExample)
        {
            MessageBox.Show(Window.GetWindow(this), "Сначала создайте собственное задание на вкладке «Раскрой». " +
                "Учебные позиции не смешиваются с вашим заказом.", "Раскрой");
            return;
        }
        if (!Ask($"{Blank.Status}: {Blank.RawLength}.\nПеренести в заказ как полную длину? " +
            "Это независимый снимок. При последующих изменениях детали строка не обновится автоматически.")) return;
        if (Workspace.SendBlankToCutting()) Transferred?.Invoke();
        else MessageBox.Show(Window.GetWindow(this), "Проверьте длину, лимит строк заказа и ключ материала (до 256 знаков вместе с ID).", "Перенос не выполнен");
    }
}
