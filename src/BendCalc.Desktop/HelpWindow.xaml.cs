using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

public partial class HelpWindow : Window
{
    public HelpWindow(string query = "")
    {
        InitializeComponent();
        Search.Text = query;
        UpdateTopics();
        Loaded += (_, _) => { Search.Focus(); Search.SelectAll(); };
    }

    private void Filter(object sender, TextChangedEventArgs e) { if (Topics != null) UpdateTopics(); }
    private void ShowAll(object sender, RoutedEventArgs e) => Search.Clear();
    private void UpdateTopics()
    {
        Topics.ItemsSource = Help.Search(Search.Text);
        Topics.SelectedIndex = Topics.Items.Count > 0 ? 0 : -1;
        RefreshPage();
    }
    private void ReadTopic(object sender, SelectionChangedEventArgs e) => RefreshPage();
    private void RefreshPage()
    {
        var page = Topics.SelectedItem as HelpPage;
        TopicTitle.Text = page?.Title ?? "Ничего не найдено";
        TopicText.Text = page?.Text ?? "Введите другое слово или откройте все темы.";
        Body.ScrollToTop();
    }
    private void HelpKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Search.Focus(); Search.SelectAll(); e.Handled = true;
        }
    }
}

internal sealed class DimensionWindow : Window
{
    private readonly TextBox input;
    public string Value => input.Text;

    public DimensionWindow(Field field)
    {
        Style = (Style)System.Windows.Application.Current.FindResource("AppWindow");
        Title = "Размер на эскизе · BendCalc";
        Width = 355;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) };
        input = new TextBox { Text = field.Text, MaxLength = field.Limit, Margin = new Thickness(0, 8, 0, 12) };
        System.Windows.Automation.AutomationProperties.SetName(input, field.AccessibleName);
        panel.Children.Add(new TextBlock { Text = field.AccessibleName, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(input);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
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
