using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BendCalc.Desktop;
using BendCalc.Desktop.Presentation;

internal static partial class Program
{
    private static void ContextHelpChecks(MainWindow main)
    {
        var workspace = (Workspace)main.DataContext;
        var tabs = (TabControl)main.FindName("Modes");
        workspace.NewDocument();
        tabs.SelectedItem = main.FindName("GeometryTab");
        Pump(main);
        var height = Children<TextBox>(main).First(b => b.DataContext is Field { Key: "H" });
        var radius = Children<TextBox>(main).First(b => b.DataContext is Field { Key: "Rin" });
        var section = Children<TextBox>(main).First(b => b.DataContext is Field { Key: "size" });
        var before = workspace.Drawing.Model;
        Check(HelpContext.Resolve(main, height) == "GEO-T03" && HelpContext.Resolve(main, radius) == "bases" &&
            HelpContext.Resolve(main, section) == "section", "Field F1 not specific to the current editor");

        static void Press(UIElement target, Key key)
        {
            Keyboard.Focus(target);
            Pump(Window.GetWindow(target)!);
            var keyEvent = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!,
                Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(keyEvent);
        }

        Press(height, Key.F1);
        Pump(main);
        var help = main.OwnedWindows.OfType<HelpWindow>().Single();
        Pump(help);
        var topics = (ListBox)help.FindName("Topics");
        var search = (TextBox)help.FindName("Search");
        var results = (ListBox)help.FindName("Matches");
        var back = (Button)help.FindName("BackButton");
        var next = (Button)help.FindName("ForwardButton");
        Check(search.Text == "" && topics.Items.Count == Help.All.Count && topics.SelectedItem is HelpPage { Id: "GEO-T03" },
            "Context F1 filtered the table of contents");
        HelpWindow.OpenTopic(main, "BC-005");
        Pump(help);
        Check(main.OwnedWindows.OfType<HelpWindow>().Count() == 1 && topics.SelectedItem is HelpPage { Id: "BC-005" } &&
            search.Text == "" && topics.Items.Count == Help.All.Count, "A second F1 lost the active guide or showed the wrong code");
        back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(topics.SelectedItem is HelpPage { Id: "GEO-T03" }, "Help history did not return to the template");
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(topics.SelectedItem is HelpPage { Id: "BC-005" }, "Forward history did not restore the code");
        search.Text = "qzx-nonexistent-734081";
        Pump(help);
        Check(topics.IsVisible && topics.Items.Count == Help.All.Count && results.Items.Count == 0 &&
            ((TextBlock)help.FindName("SearchStatus")).Text.Contains("не найдено", StringComparison.OrdinalIgnoreCase),
            "Unsuccessful search concealed navigation or lacked a recovery hint");
        search.Text = "BC-009";
        Pump(help);
        Press(search, Key.Enter);
        Pump(help);
        Check(topics.SelectedItem is HelpPage { Id: "BC-009" } && topics.Items.Count == Help.All.Count,
            "Search did not navigate precisely to a diagnostic");
        ((Button)help.FindName("ClearSearch")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(help);
        Check(search.Text.Length == 0 && topics.SelectedItem is HelpPage { Id: "BC-009" } &&
            ((Button)help.FindName("TrainingButton")).IsVisible, "Clear lost topic or replay action");
        bool replayed = false;
        help.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            var training = help.OwnedWindows.OfType<OnboardingWindow>().FirstOrDefault();
            if (training is null) return;
            try
            {
                replayed = training.IsVisible;
                HelpWindow.OpenTopic(training, "tutorial");
                var manual = training.OwnedWindows.OfType<HelpWindow>().Single();
                Pump(manual);
                Check(!((Button)manual.FindName("TrainingButton")).IsVisible &&
                    ((ListBox)manual.FindName("Topics")).SelectedItem is HelpPage { Id: "tutorial" },
                    "Recursive training invitation or wrong article");
                manual.Close();
            }
            finally { training.Close(); }
        }));
        ((Button)help.FindName("TrainingButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(help);
        Check(replayed && !workspace.IsDirty, "Replay did not open an isolated training session");
        HelpWindow.OpenTopic(main, "start");
        Pump(help);
        var link = Children<Button>((FrameworkElement)help.FindName("RelatedLinks")).First(b => b.Tag is string);
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(help);
        Check(topics.SelectedItem is HelpPage page && page.Id == (string)link.Tag, "Related topic not followed");
        help.Width = 685; help.Height = 460;
        Pump(help);
        Check(topics.ActualHeight > 90 && ((FrameworkElement)help.FindName("Body")).ActualWidth > 230,
            "Narrow help window obscures the document or contents");
        Capture(help, "context-help");
        help.Close();
        Check(ReferenceEquals(before, workspace.Drawing.Model) && !workspace.IsDirty, "F1 changed the project");

        height.SetCurrentValue(TextBox.TextProperty, "");
        Pump(main);
        Check(HelpContext.Resolve(main, height) == "BC-001" && HelpContext.Resolve(main, radius) == "bases",
            "An unrelated error displaced the focused field topic");
        var issue = Children<Button>(main).First(b => b.IsVisible && b.DataContext is Notice { Code: "BC-001" });
        issue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(main);
        var errorHelp = main.OwnedWindows.OfType<HelpWindow>().Single();
        Check(((ListBox)errorHelp.FindName("Topics")).SelectedItem is HelpPage { Id: "BC-001" },
            "Diagnostic link did not open its exact article");
        errorHelp.Close();
        workspace.NewDocument();
        foreach (var (tab, id) in new[] { ("BlankTab", "blank"), ("BatchTab", "batch"), ("ToolsTab", workspace.ActiveMethod.Id),
            ("SpatialTab", "spatial"), ("CutTab", "cut") })
        {
            tabs.SelectedItem = main.FindName(tab);
            Pump(main);
            Check(HelpContext.Resolve(main, tabs) == id, "Incorrect F1 on " + tab);
        }
        workspace.Cutting.LoadExample();
        workspace.Cutting.Demands[0].Confirmed = false;
        var calculation = workspace.Cutting.CalculateAsync();
        var frame = new DispatcherFrame();
        _ = calculation.ContinueWith(_ => main.Dispatcher.BeginInvoke(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        calculation.GetAwaiter().GetResult();
        Pump(main);
        var cutIssues = Children<ListBox>(main).Single(list => list.Name == "CutDiagnostics");
        var unconfirmed = Children<ListBoxItem>(cutIssues).First(row => row.Content is string line &&
            line.StartsWith("CUT_STATE ", StringComparison.Ordinal));
        Press(unconfirmed, Key.F1);
        Pump(main);
        var cutGuide = main.OwnedWindows.OfType<HelpWindow>().Single();
        Check(((ListBox)cutGuide.FindName("Topics")).SelectedItem is HelpPage { Id: "CUT_STATE" },
            "Stock diagnostics opened the generic tab instead of the specific cause");
        cutGuide.Close();
        workspace.NewDocument();
        Pump(main);

        void VerifyDialog(Window dialog, string id)
        {
            dialog.Owner = main;
            dialog.ShowActivated = false;
            dialog.ShowInTaskbar = false;
            dialog.Show();
            try
            {
                Pump(dialog);
                var button = Children<Button>(dialog).Single(x => x.IsVisible && Equals(x.Content, "Справка · F1"));
                Press(dialog is OutputWindow ? (ComboBox)dialog.FindName("LengthChoice") : button, Key.F1);
                Pump(dialog);
                var guide = dialog.OwnedWindows.OfType<HelpWindow>().Single();
                var contents = (ListBox)guide.FindName("Topics");
                Check(contents.SelectedItem is HelpPage page && page.Id == id &&
                    ((TextBox)guide.FindName("Search")).Text.Length == 0, "Dialog F1 missed " + id);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(dialog);
                Check(dialog.OwnedWindows.OfType<HelpWindow>().Single() == guide, "Help button opened duplicate window");
                if (dialog is ReportWindow report)
                {
                    var diagnostics = (ListBox)report.FindName("ReportDiagnostics");
                    var warning = Children<ListBoxItem>(diagnostics).First(row =>
                        row.DataContext is BendCalc.Infrastructure.Export.ReportItem item && item.Name.StartsWith("BC-011"));
                    Press(warning, Key.F1);
                    Check(contents.SelectedItem is HelpPage { Id: "BC-011" }, "Report diagnostic did not open its own article");
                }
                if (dialog is BendCalc.Desktop.Coordinates.CoordinateWindow)
                {
                    var editor = Children<TabControl>(dialog).Single();
                    editor.SelectedIndex = 2;
                    Pump(dialog);
                    Press(editor, Key.F1);
                    Check(contents.SelectedItem is HelpPage { Id: "templates" }, "Template editor F1 missed");
                }
                guide.Close();
            }
            finally { dialog.Close(); }
        }
        VerifyDialog(new OutputWindow(new OutputPreferences(workspace.DisplayUnits)), "output");
        VerifyDialog(new DxfWindow(workspace), "dxf");
        VerifyDialog(new ReportWindow(workspace, false), "report");
        VerifyDialog(new BatchImportWindow(workspace.Batch, "B\tH\r\n90\t60"), "batch.import");
        VerifyDialog(new BatchCutWindow(workspace.PrepareBatchTransfer()), "batch.cut");
        VerifyDialog(new BendCalc.Desktop.Sheet.SheetWindow(), "sheet");
        VerifyDialog(new BendCalc.Desktop.Coordinates.CoordinateWindow(), "coordinates");
        var folder = Directory.CreateTempSubdirectory("BendCalc-QA-Help-");
        try { VerifyDialog(new BendCalc.Desktop.Profiles.ProfileWindow(folder.FullName), "profiles"); }
        finally { folder.Delete(true); }
        Check(!workspace.IsDirty, "Dialog F1 dirtied project");
    }
}
