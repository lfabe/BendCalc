using System.IO;
using System.Windows;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;
using Microsoft.Win32;

namespace BendCalc.Desktop;

public partial class ReportWindow : Window
{
    private readonly Workspace workspace;
    private readonly CalculationReport snapshot;
    private readonly bool row;

    public ReportWindow(Workspace source, bool selectedRow)
    {
        workspace = source;
        row = selectedRow;
        var header = source.ReportIdentityFor(row);
        snapshot = source.CreateReport(row, header, DateTimeOffset.Now);
        InitializeComponent();
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        DataContext = snapshot;
        Description.Text = row ? "Исполнение · " + source.Batch.Selected!.Summary : "Деталь · " + source.FormName;
        PartSketch.Drawing = row ? source.Batch.Selected!.Drawing : source.Drawing;
        if (PartSketch.Drawing?.Model == null) PartSketch.Visibility = Visibility.Collapsed;
        Designation.Text = header.Designation;
        PartName.Text = header.PartName;
        Variant.Text = header.Variant;
        Author.Text = header.Author;
        Reviewer.Text = header.Reviewer;
        Designation.IsReadOnly = PartName.IsReadOnly = Variant.IsReadOnly = row;
        RememberWhat.Text = row ? "Сохранить автора и проверяющего в проекте" : "Сохранить реквизиты в проекте";
        Note.Text = row ? "Для исправления обозначения, наименования или номера измените строку ведомости."
            : "Заполните нужные поля. Имена пользователя и компьютера автоматически не подставляются.";
    }

    public static void OpenFor(Window owner, Workspace source, bool selectedRow)
    {
        try { new ReportWindow(source, selectedRow) { Owner = owner }.ShowDialog(); }
        catch (Exception error) when (BatchImportWindow.IsFileProblem(error))
        {
            MessageBox.Show(owner, error.Message, "Расчётный лист", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportPdf(object sender, RoutedEventArgs e) => Export("pdf", "Расчётный лист PDF", PdfReport.WriteNew);

    private void ExportHtml(object sender, RoutedEventArgs e) => Export("html", "Печатный HTML",
        static (path, report) => HtmlReport.WriteNew(path, HtmlReport.Render(report)));

    private void Export(string extension, string name, Action<string, CalculationReport> write)
    {
        try
        {
            var meta = snapshot.Identity with { Author = Author.Text, Reviewer = Reviewer.Text };
            if (!row) meta = meta with { Designation = Designation.Text, PartName = PartName.Text, Variant = Variant.Text };
            Workspace.ValidateIdentity(meta);
            var dialog = new SaveFileDialog
            {
                Filter = $"{name} (*.{extension})|*.{extension}", DefaultExt = "." + extension, AddExtension = true,
                FileName = "Расчётный лист", OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) != true) return;
            if (File.Exists(dialog.FileName)) throw new IOException("Файл уже существует. Выберите новое имя.");
            write(dialog.FileName, snapshot with { Identity = meta });
            if (Remember.IsChecked == true) workspace.RememberIdentity(meta, row);
            DialogResult = true;
        }
        catch (Exception error) when (BatchImportWindow.IsFileProblem(error))
        {
            MessageBox.Show(this, error.Message, "Сохранение листа", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
