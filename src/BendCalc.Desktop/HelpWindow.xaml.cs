using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

/// <summary>Local articles, links and history. Search never replaces the contents list.</summary>
public partial class HelpWindow : Window
{
    private readonly List<HelpPage> history = [];
    private int position = -1;
    private bool updating;

    public HelpWindow(string query = "") : this(Article("start"), query) { }

    public static HelpWindow ForTopic(string id) => new(Article(id), "");

    private static HelpPage Article(string id) => Help.Find(id) ?? Help.Find("start") ?? Help.All[0];

    public static void OpenTopic(Window owner, string id)
    {
        // Non-modal so an engineer can keep reading while entering dimensions.
        var previous = owner.OwnedWindows.OfType<HelpWindow>().FirstOrDefault();
        if (previous is not null)
        {
            previous.Search.Clear();
            previous.Navigate(Article(id));
            if (previous.WindowState == WindowState.Minimized) previous.WindowState = WindowState.Normal;
            previous.Activate();
            previous.Body.Focus();
            return;
        }
        var guide = ForTopic(id);
        guide.Owner = owner;
        guide.Show();
    }

    private HelpWindow(HelpPage initial, string query)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        var contents = new ListCollectionView(Help.All.ToArray());
        contents.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HelpPage.Category)));
        Topics.ItemsSource = contents;
        Search.Text = query;
        Navigate(Matches.Items.OfType<HelpPage>().FirstOrDefault() ?? initial);
        Loaded += (_, _) =>
        {
            for (Window? ancestor = Owner; ancestor is not null; ancestor = ancestor.Owner)
                if (ancestor is OnboardingWindow) TrainingButton.Visibility = Visibility.Collapsed;
            Topics.ScrollIntoView(history[position]);
            if (Search.Text.Length > 0) FindText();
            else Body.Focus();
        };
    }

    private void ReplayTutorial(object sender, RoutedEventArgs e) => OnboardingWindow.Run(this);
    private void CloseHelp(object sender, RoutedEventArgs e) => Close();
    private void ResetSearch(object sender, RoutedEventArgs e) { Search.Clear(); FindText(); }
    private void FindText() { Search.Focus(); Search.SelectAll(); }

    private void Filter(object sender, TextChangedEventArgs e)
    {
        if (Matches is null) return;
        string query = Search.Text.Trim();
        SearchLabel.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearch.IsEnabled = Search.Text.Length > 0;
        Results.Visibility = query.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Matches.ItemsSource = query.Length == 0 ? null : Help.Search(query);
        Matches.Visibility = Matches.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SearchStatus.Text = query.Length == 0 ? "" : Matches.Items.Count == 0 ? "Ничего не найдено. Измените запрос или выберите статью в оглавлении."
            : $"Найдено: {Matches.Items.Count} · Enter откроет статью";
        UpdateDetailHint();
    }

    private void ReadTopic(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && Topics.SelectedItem is HelpPage page) Navigate(page);
    }

    private void ReadMatch(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && Matches.SelectedItem is HelpPage page) Navigate(page);
    }

    private void Navigate(HelpPage page)
    {
        if (position < 0 || history[position].Id != page.Id)
        {
            if (position + 1 < history.Count) history.RemoveRange(position + 1, history.Count - position - 1);
            if (history.Count == 100) history.RemoveAt(0);
            history.Add(page);
            position = history.Count - 1;
        }
        Display(page);
    }

    private void Previous(object sender, RoutedEventArgs e) => Move(-1);
    private void Next(object sender, RoutedEventArgs e) => Move(1);
    private void Move(int delta)
    {
        int next = position + delta;
        if (next < 0 || next >= history.Count) return;
        position = next;
        Display(history[position]);
        Body.Focus();
    }

    private void Display(HelpPage page)
    {
        updating = true;
        try
        {
            Topics.SelectedItem = page;
            Topics.ScrollIntoView(page);
            if ((Matches.SelectedItem as HelpPage)?.Id != page.Id) Matches.SelectedIndex = -1;
            PresentArticle(page);
            Body.ScrollToTop();
            BackButton.IsEnabled = position > 0;
            ForwardButton.IsEnabled = position + 1 < history.Count;
            RelatedLinks.Children.Clear();
            foreach (var target in page.Related.Select(Help.Find).OfType<HelpPage>().DistinctBy(item => item.Id))
            {
                if (target.Id == page.Id) continue;
                var link = new Button
                {
                    Content = new TextBlock { Text = target.Title, TextWrapping = TextWrapping.Wrap, MaxWidth = 205 },
                    Tag = target.Id, HorizontalContentAlignment = HorizontalAlignment.Left
                };
                AutomationProperties.SetName(link, target.Title);
                link.Click += (_, _) => { Navigate(target); Body.Focus(); };
                RelatedLinks.Children.Add(link);
            }
            Related.Visibility = RelatedLinks.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { updating = false; }
    }

    private void ScrollArticle(object sender, MouseWheelEventArgs e)
    {
        // The read-only text editor is selectable but the whole article scrolls together.
        Body.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            { RoutedEvent = MouseWheelEvent, Source = Body });
        e.Handled = true;
    }

    private void HelpKeys(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Inspection.Visibility == Visibility.Visible && InspectKey(key)) { e.Handled = true; return; }
        switch (key)
        {
            case Key.Escape: Close(); break;
            case Key.F1: Navigate(Article("keyboard")); Body.Focus(); break;
            case Key.F when Keyboard.Modifiers == ModifierKeys.Control: FindText(); break;
            case Key.D when Keyboard.Modifiers == ModifierKeys.Control:
                Details.IsExpanded = !Details.IsExpanded;
                if (Details.IsExpanded) TopicText.Focus();
                else Body.Focus();
                Details.BringIntoView(new Rect(0, 0, 4, 4));
                break;
            case Key.Home when Keyboard.Modifiers == ModifierKeys.Control:
                TopicText.Select(0, 0); Body.ScrollToTop(); Body.Focus(); break;
            case Key.Left when Keyboard.Modifiers == ModifierKeys.Alt: Move(-1); break;
            case Key.Right when Keyboard.Modifiers == ModifierKeys.Alt: Move(1); break;
            case Key.Down when Search.IsKeyboardFocusWithin && Matches.Items.Count != 0:
                Matches.SelectedIndex = 0;
                Matches.UpdateLayout();
                (Matches.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                break;
            case Key.Enter when Search.IsKeyboardFocusWithin || Matches.IsKeyboardFocusWithin || e.OriginalSource == Search:
                if ((Matches.SelectedItem ?? Matches.Items.OfType<HelpPage>().FirstOrDefault()) is HelpPage found)
                {
                    Navigate(found);
                    Body.Focus();
                }
                break;
            case Key.Enter when Topics.IsKeyboardFocusWithin: Body.Focus(); break;
            default: return;
        }
        e.Handled = true;
    }
}

internal sealed class DimensionWindow : Window
{
    private readonly TextBox input;
    public string Value => input.Text;

    public DimensionWindow(Field field, string topic)
    {
        Style = (Style)System.Windows.Application.Current.FindResource("AppWindow");
        HelpContext.SetTopic(this, topic);
        Title = "Размер на эскизе · BendCalc";
        Width = 390;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) };
        input = new TextBox { Text = field.Text, MaxLength = field.Limit, Margin = new Thickness(0, 8, 0, 12) };
        System.Windows.Automation.AutomationProperties.SetName(input, field.AccessibleName);
        panel.Children.Add(new TextBlock { Text = field.AccessibleName, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(input);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(HelpContext.Guide());
        var accept = new Button { Content = "Применить", IsDefault = true };
        accept.Click += (_, _) => DialogResult = true;
        actions.Children.Add(accept);
        actions.Children.Add(new Button { Content = "Отмена", IsCancel = true });
        panel.Children.Add(actions);
        Content = panel;
        Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
    }
}

internal sealed class ArchiveWindow : Window
{
    public ArchiveWindow(ArchiveException error)
    {
        Style = (Style)System.Windows.Application.Current.FindResource("AppWindow");
        HelpContext.SetTopic(this, HelpContext.Diagnostic(error.Message) ?? "projects");
        Title = "Архив · BendCalc";
        Width = 690;
        Height = 515;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new DockPanel { Margin = new Thickness(18) };
        var note = new TextBlock { Text = error.Message + "\nАрхивный снимок, не для производства.",
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(note, Dock.Top);
        layout.Children.Add(note);
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        actions.Children.Add(HelpContext.Guide());
        if (error.CanRecalculate)
        {
            var accept = new Button { Content = "Открыть отдельный пересчёт" };
            accept.Click += (_, _) => DialogResult = true;
            actions.Children.Add(accept);
        }
        actions.Children.Add(new Button { Content = "Закрыть", IsCancel = true });
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(actions);
        layout.Children.Add(new TextBox { Text = error.Archive, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top });
        Content = layout;
    }
}
