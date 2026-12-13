using System.IO;
using System.Windows;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;
using Microsoft.Win32;

namespace BendCalc.Desktop;

public partial class ReportWindow : Window
{
    private readonly Action<ReportIdentity> remember;
    private readonly CalculationReport snapshot;
    private readonly bool row;

    public ReportWindow(Workspace source, bool selectedRow) : this(source.PartSheet(selectedRow)) { }

    public ReportWindow(SheetPreview request)
    {
        row = request.Row;
        remember = request.Remember;
        snapshot = request.Snapshot;
        var header = snapshot.Identity;
        InitializeComponent();
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        DataContext = snapshot;
        Description.Text = request.Caption;
        PartSketch.Drawing = request.Part;
        Curve.Scene = request.Scene;
        if (request.Part?.Model == null) PartSketch.Visibility = Visibility.Collapsed;
        if (request.Scene == null) Curve.Visibility = Visibility.Collapsed;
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

    public static void OpenFor(Window owner, Workspace source, bool selectedRow) =>
        OpenFor(owner, () => source.PartSheet(selectedRow));

    public static void OpenFor(Window owner, Func<SheetPreview> create)
    {
        try { new ReportWindow(create()) { Owner = owner }.ShowDialog(); }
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
            if (Remember.IsChecked == true) remember(meta);
            DialogResult = true;
        }
        catch (Exception error) when (BatchImportWindow.IsFileProblem(error))
        {
            MessageBox.Show(this, error.Message, "Сохранение листа", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
