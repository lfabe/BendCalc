using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Projects;
using Microsoft.Win32;

namespace BendCalc.Desktop;

public partial class MainWindow : Window
{
    private const string Filter = "Проект BendCalc (*.bcproj)|*.bcproj";
    private readonly Workspace workspace = new();
    private WeakReference<FrameworkElement>? lastEditor;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = workspace;
        // Only a successfully adopted project controls the independent calculation windows.
        OutputUnits.Choose(workspace.DisplayUnits);
        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(Workspace.DisplayUnits))
                OutputUnits.Choose(workspace.DisplayUnits);
        };
        Diagram.EditRequested += EditDimension;
        BlankPanel.Transferred += () => Modes.SelectedItem = CutTab;
        BatchPanel.Transferred += () => Modes.SelectedItem = CutTab;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += (_, _) => Adapt();
    }

    private void Resized(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded) Adapt();
    }

    private void Adapt()
    {
        bool compact = ActualWidth < 1060;
        CatalogColumn.Width = new GridLength(compact ? 0 : 218);
        SideCatalog.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactCatalog.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        EditorColumn.Width = new GridLength(ActualWidth < 900 ? 255 : 306);
        Limits.Visibility = ActualWidth < 940 || ActualHeight < 680 ? Visibility.Collapsed : Visibility.Visible;
        var maximum = Math.Max(90, Math.Floor((ActualHeight - 335) * .5));
        BreakdownRow.MaxHeight = maximum;
        BreakdownRow.Height = new GridLength(Math.Clamp(BreakdownRow.Height.Value, 95, Math.Max(95, maximum)));
    }

    private void KeyShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1)
        {
            e.Handled = true;
            ShowHelp(ResolveHelp(e.OriginalSource as DependencyObject));
            return;
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            SaveProject(true);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.P when Modes.SelectedItem == GeometryTab || Modes.SelectedItem == BlankTab:
                ReportWindow.OpenFor(this, workspace, false); break;
            case Key.P when Modes.SelectedItem == BatchTab && workspace.Batch.HasSelection:
                ReportWindow.OpenFor(this, workspace, true); break;
            case Key.P when Modes.SelectedItem == SpatialTab:
                ReportWindow.OpenFor(this, workspace.Spatial.Sheet); break;
            case Key.P when Modes.SelectedItem == ToolsTab:
                ReportWindow.OpenFor(this, workspace.MethodSheet); break;
            case Key.U: ShowOutput(); break;
            case Key.N: NewProject(); break;
            case Key.O: OpenProject(false); break;
            case Key.S: SaveProject(false); break;
            case Key.Z: workspace.Undo(); break;
            case Key.Y: workspace.Redo(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OutputClick(object sender, RoutedEventArgs e) => ShowOutput();
    private void ShowOutput()
    {
        var draft = new OutputPreferences(workspace.DisplayUnits);
        if (new OutputWindow(draft) { Owner = this }.ShowDialog() == true)
            workspace.ChooseOutput(draft.Value);
    }

    private void NewClick(object sender, RoutedEventArgs e) => NewProject();
    private void OpenClick(object sender, RoutedEventArgs e) => OpenProject(false);
    private void SaveClick(object sender, RoutedEventArgs e) => SaveProject(false);
    private void CopyClick(object sender, RoutedEventArgs e) => SaveProject(true);
    private void BackupClick(object sender, RoutedEventArgs e) => OpenProject(true);
    private void DxfClick(object sender, RoutedEventArgs e)
    {
        if (new DxfWindow(workspace) { Owner = this }.ShowDialog() == true)
        {
            Parameters.ScrollToTop();
            Diagram.Fit();
        }
    }
    private void DxfCheck(object sender, RoutedEventArgs e) => new DxfWindow(workspace, true) { Owner = this }.ShowDialog();
    private void ReportPart(object sender, RoutedEventArgs e) => ReportWindow.OpenFor(this, workspace, false);
    private void HelpClick(object sender, RoutedEventArgs e) => ShowHelp(ResolveHelp(MainGuide));
    private string ResolveHelp(DependencyObject? source)
    {
        if (source == MainGuide && lastEditor != null && lastEditor.TryGetTarget(out var editor) &&
            editor.IsVisible && GetWindow(editor) == this) source = editor;
        return HelpContext.Resolve(this, source);
    }
    private void UndoClick(object sender, RoutedEventArgs e) => workspace.Undo();
    private void RedoClick(object sender, RoutedEventArgs e) => workspace.Redo();
    private void ZoomInClick(object sender, RoutedEventArgs e) => Diagram.Zoom(1.2);
    private void ZoomOutClick(object sender, RoutedEventArgs e) => Diagram.Zoom(1 / 1.2);
    private void FitClick(object sender, RoutedEventArgs e) => Diagram.Fit();
    private void MethodReport(object sender, RoutedEventArgs e) => ReportWindow.OpenFor(this, workspace.MethodSheet);
    private void CoordinatesClick(object sender, RoutedEventArgs e)
    {
        try { new Coordinates.CoordinateWindow { Owner = this }.ShowDialog(); }
        catch (Exception failure) when (BatchImportWindow.IsFileProblem(failure))
        { MessageBox.Show(this, failure.Message, "Координаты и шаблоны", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void StripClick(object sender, RoutedEventArgs e)
    {
        try { new Sheet.SheetWindow { Owner = this }.ShowDialog(); }
        catch (Exception failure) when (BatchImportWindow.IsFileProblem(failure))
        { MessageBox.Show(this, failure.Message, "Листовая развёртка", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void ProfilesClick(object sender, RoutedEventArgs e)
    {
        try { new Profiles.ProfileWindow { Owner = this }.ShowDialog(); }
        catch (Exception failure) when (BatchImportWindow.IsFileProblem(failure))
        { MessageBox.Show(this, failure.Message, "Профили", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void MethodHelp(object sender, RoutedEventArgs e) => ShowHelp(workspace.ActiveMethod.Id);
    private void ChangeMethod(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        MethodEditor.ScrollToTop();
        MethodReading.ScrollToTop();
    }
    private void OwnMethod(object sender, RoutedEventArgs e)
    {
        if (Ask("Очистить ввод этой методики и перейти к собственным данным?"))
        {
            workspace.ClearMethod();
            MethodEditor.ScrollToTop();
        }
    }
    private void ExampleClick(object sender, RoutedEventArgs e)
    {
        if (workspace.MethodFields.Any(f => f.Text.Length > 0) && !Ask("Заменить текущий ввод этой методики демонстрационным примером?")) return;
        workspace.LoadExample();
        MethodEditor.ScrollToTop();
    }

    private void ShowHelp(string id) => HelpWindow.OpenTopic(this, id);

    internal string CurrentHelp(object? context)
    {
        if (Modes.SelectedItem == BatchTab)
            return context is BatchRow { IsValid: false } row ? row.Notices.FirstOrDefault()?.Code ?? "batch" : "batch";
        if (Modes.SelectedItem == CutTab) return "cut";
        if (Modes.SelectedItem == SpatialTab) return "spatial";
        if (Modes.SelectedItem == BlankTab)
        {
            if (context is AllowanceRow) return "allowances";
            if (context is Field field && workspace.Blank.MaterialFields.Contains(field)) return "density";
            return "blank";
        }
        if (Modes.SelectedItem == ToolsTab)
            return context is Field input ? FieldError(input, workspace.Evaluation.Diagnostics) ?? workspace.ActiveMethod.Id
                : workspace.ActiveMethod.Id;
        if (context is BendCalc.Geometry.TemplateInfo template) return template.Id;
        if (context is Field dimension)
        {
            if (FieldError(dimension, workspace.Drawing.Diagnostics) is { } code) return code;
            if (workspace.SectionFields.Contains(dimension)) return "section";
            if (workspace.PositionFields.Contains(dimension)) return "geometry";
            if (workspace.IsChain) return "chain";
            return HelpContext.DimensionTopic(dimension, workspace.SelectedForm?.Id ?? "geometry");
        }
        if (context is ChainLink || workspace.IsChain) return "chain";
        return "geometry";
    }

    private static string? FieldError(Field field, IReadOnlyList<Notice> notices)
    {
        string alias = field.Key switch
        {
            "size" => "Сечение", "height" => "Высота сечения", "orientation" => "Ориентация сечения",
            "heading" => "ψ", _ => field.Key
        };
        return notices.FirstOrDefault(n => n.Target == field.Label || n.Target == field.Key || n.Target == alias)?.Code;
    }

    private bool Ask(string prompt) => MessageBox.Show(this, prompt, "BendCalc", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private bool ProtectEdits()
    {
        if (!workspace.IsDirty) return true;
        return MessageBox.Show(this, "Сохранить изменения проекта?", "BendCalc", MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question, MessageBoxResult.Cancel) switch
        {
            MessageBoxResult.Yes => SaveProject(false),
            MessageBoxResult.No => true,
            _ => false
        };
    }
    private void ConfirmClose(object? sender, CancelEventArgs e)
    {
        e.Cancel = !ProtectEdits();
        if (!e.Cancel) workspace.Cutting.Cancel();
    }

    private void NewProject()
    {
        if (!ProtectEdits()) return;
        workspace.NewDocument();
        Modes.SelectedIndex = 0;
        Diagram.Fit();
        Parameters.ScrollToTop();
    }
    private void ResetClick(object sender, RoutedEventArgs e)
    {
        var name = workspace.IsChain ? "Заменить цепочку исходной П-скобой?" : "Восстановить исходный пример формы и сечение?";
        if (!Ask(name)) return;
        workspace.ResetPart();
        Parameters.ScrollToTop();
        Diagram.Fit();
    }

    private static bool IsProjectError(Exception ex) => ex is IOException or UnauthorizedAccessException
        or ArgumentException or FormatException or NotSupportedException or InvalidOperationException or OverflowException;

    private void OpenProject(bool backup)
    {
        var dialog = new OpenFileDialog
        {
            Title = backup ? "Выберите исходное имя проекта для чтения .bak" : "Открыть проект",
            Filter = Filter, CheckFileExists = !backup, Multiselect = false, DefaultExt = ".bcproj"
        };
        if (dialog.ShowDialog(this) != true || !ProtectEdits()) return;
        try
        {
            string? approved = null;
            bool recalculate = false;
            while (true)
            {
                try
                {
                    workspace.Open(dialog.FileName, backup, recalculate, approved);
                    break;
                }
                catch (UnverifiedBackupException candidate)
                {
                    if (!Ask(candidate.Message + Environment.NewLine + "Открыть кандидата отдельно как новый проект?")) return;
                    approved = candidate.Fingerprint;
                    recalculate = false;
                }
                catch (ArchiveException archive)
                {
                    var viewer = new ArchiveWindow(archive) { Owner = this };
                    if (viewer.ShowDialog() != true || !archive.CanRecalculate) return;
                    recalculate = true;
                }
            }
            Diagram.Fit();
            Parameters.ScrollToTop();
            MethodEditor.ScrollToTop();
            if (workspace.NeedsNewPath)
                MessageBox.Show(this, "Открыта отдельная копия. Для сохранения выберите новый файл.", "BendCalc");
        }
        catch (Exception ex) when (IsProjectError(ex))
        {
            MessageBox.Show(this, ex.Message, "Проект не открыт", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool SaveProject(bool saveAs)
    {
        bool choose = saveAs || workspace.NeedsNewPath;
        while (true)
        {
            try
            {
                if (choose)
                {
                    var dialog = new SaveFileDialog
                    {
                        Title = "Сохранить как новый проект", Filter = Filter, AddExtension = true,
                        DefaultExt = ".bcproj", OverwritePrompt = false, CheckPathExists = true
                    };
                    if (dialog.ShowDialog(this) != true) return false;
                    workspace.SaveAs(dialog.FileName);
                }
                else workspace.Save();
                return true;
            }
            catch (ProjectConflictException ex)
            {
                if (!Ask(ex.Message + Environment.NewLine + "Выбрать новое имя?")) return false;
                choose = true;
            }
            catch (Exception ex) when (IsProjectError(ex))
            {
                MessageBox.Show(this, ex.Message, "Проект не сохранён", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }
    }

    private void ToChainClick(object sender, RoutedEventArgs e)
    {
        if (!Ask("Преобразовать форму в отдельные звенья? Связанные размеры шаблона станут независимыми.")) return;
        workspace.EditAsChain();
        Parameters.ScrollToTop();
    }

    private void AddLine(object sender, RoutedEventArgs e) => Append(false);
    private void AddArc(object sender, RoutedEventArgs e) => Append(true);
    private void Append(bool arc)
    {
        if (!workspace.CanAdd) return;
        workspace.AddLink(arc);
        EditDimension(workspace.Links[^1].Size, false);
    }
    private static string LinkId(object sender) => ((ChainLink)((FrameworkElement)sender).DataContext).Id;
    private void InsertLine(object sender, RoutedEventArgs e) => workspace.AddLink(false, LinkId(sender));
    private void InsertArc(object sender, RoutedEventArgs e) => workspace.AddLink(true, LinkId(sender));
    private void MoveUp(object sender, RoutedEventArgs e) => workspace.MoveLink(LinkId(sender), -1);
    private void MoveDown(object sender, RoutedEventArgs e) => workspace.MoveLink(LinkId(sender), 1);
    private void DuplicateLink(object sender, RoutedEventArgs e) => workspace.CopyLink(LinkId(sender));
    private void DeleteLink(object sender, RoutedEventArgs e) => workspace.RemoveLink(LinkId(sender));

    private void TermSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: Term term }) Diagram.SelectTerm(term.Id);
    }
    private void EditorFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is FrameworkElement element && element != MainGuide)
            lastEditor = new(element);
        if (e.NewFocus is TextBox { DataContext: Field field } && Modes.SelectedIndex == 0) Diagram.Highlight(field);
    }
    private void EditDimension(Field field, bool direct)
    {
        if (direct)
        {
            var dialog = new DimensionWindow(field, CurrentHelp(field)) { Owner = this };
            if (dialog.ShowDialog() == true) field.Text = dialog.Value;
            return;
        }
        if (workspace.IsChain && workspace.Links.FirstOrDefault(link =>
            link.Size == field || link.Sweep == field) is { } target)
        {
            ChainList.ScrollIntoView(target);
            ChainList.UpdateLayout();
        }
        if (FindEditor(Parameters, field) is not { } input) return;
        input.BringIntoView();
        input.Focus();
        input.SelectAll();
    }
    private static TextBox? FindEditor(DependencyObject root, Field field)
    {
        if (root is TextBox box && box.DataContext == field) return box;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindEditor(VisualTreeHelper.GetChild(root, i), field) is { } child) return child;
        return null;
    }
}
