using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop;

/// <summary>Only registered article IDs are followed. No search query is inferred from project text.</summary>
public static class HelpContext
{
    // On a dialog this supplies both its default topic and its tunnelling F1 handler.
    // On a panel/control it narrows the topic without modifying the control's behaviour.
    public static readonly DependencyProperty TopicProperty = DependencyProperty.RegisterAttached(
        "Topic", typeof(string), typeof(HelpContext), new PropertyMetadata(null, ChangeTopic));
    public static string? GetTopic(DependencyObject target) => (string?)target.GetValue(TopicProperty);
    public static void SetTopic(DependencyObject target, string value) => target.SetValue(TopicProperty, value);

    // Attached to real Buttons, including generated diagnostic entries. "." uses the window context.
    public static readonly DependencyProperty NavigateProperty = DependencyProperty.RegisterAttached(
        "Navigate", typeof(string), typeof(HelpContext), new PropertyMetadata(null, ChangeLink));
    public static string? GetNavigate(DependencyObject target) => (string?)target.GetValue(NavigateProperty);
    public static void SetNavigate(DependencyObject target, string value) => target.SetValue(NavigateProperty, value);

    private static void ChangeTopic(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Window owner) return;
        owner.PreviewKeyDown -= Shortcut;
        if (args.NewValue is string) owner.PreviewKeyDown += Shortcut;
    }

    private static void ChangeLink(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Button button) return;
        button.Click -= Follow;
        if (args.NewValue is string) button.Click += Follow;
    }

    private static void Shortcut(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F1 || sender is not Window owner) return;
        e.Handled = true;
        HelpWindow.OpenTopic(owner, Resolve(owner, e.OriginalSource as DependencyObject));
    }

    private static void Follow(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && Window.GetWindow(button) is Window owner)
            HelpWindow.OpenTopic(owner, Resolve(owner, button));
    }

    internal static Button Guide()
    {
        var button = new Button { Content = "Справка · F1" };
        SetNavigate(button, ".");
        AutomationProperties.SetAcceleratorKey(button, "F1");
        return button;
    }

    internal static string? Diagnostic(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (text.StartsWith("CUT_", StringComparison.Ordinal))
        {
            int end = text.IndexOf(' ');
            string key = end < 0 ? text : text[..end];
            return Help.Find(key)?.Id;
        }
        if (text.Length < 6 || !text.StartsWith("BC-", StringComparison.Ordinal) ||
            text.Length > 6 && char.IsAsciiDigit(text[6])) return null;
        return Help.Find(text[..6])?.Id;
    }

    // Walk the focused control's actual ancestors. Do not use a previous selection in another tab.
    public static string Resolve(Window owner, DependencyObject? focus)
    {
        object? context = null;
        for (var node = focus; node != null && node != owner; node = Parent(node))
        {
            if (GetNavigate(node) is string id && id != "." && Help.Find(id) is { } link) return link.Id;
            if (GetTopic(node) is string key && Help.Find(key) is { } topic) return topic.Id;
            if (node is not FrameworkElement element) continue;
            if (element.DataContext is Notice issue && Help.Find(issue.Code) is { } entry) return entry.Id;
            if (element.DataContext is ReportItem item && Diagnostic(item.Name) is { } reportCode) return reportCode;
            if (node is ListBoxItem { Content: string line } && Diagnostic(line) is { } code) return code;
            if (element.DataContext is Field or TemplateInfo or ChainLink or AllowanceRow or BatchRow)
                context ??= element.DataContext;
        }
        if (owner is MainWindow main) return main.CurrentHelp(context);
        if (owner is Coordinates.CoordinateWindow coordinates) return coordinates.CurrentHelp;
        return GetTopic(owner) ?? "start";
    }

    private static DependencyObject? Parent(DependencyObject element) => element switch
    {
        Visual visual => VisualTreeHelper.GetParent(visual) ?? LogicalTreeHelper.GetParent(element),
        FrameworkContentElement child => child.Parent,
        _ => LogicalTreeHelper.GetParent(element)
    };

    internal static string DimensionTopic(Field field, string fallback) => field.Key switch
    {
        "size" or "height" or "orientation" => "section",
        "x" or "y" or "heading" => "geometry",
        _ when field.Key.StartsWith('R') || field.Unit == "°" => "bases",
        _ => fallback
    };
}
