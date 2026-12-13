using System.Windows;
using System.Windows.Controls;
using BendCalc.Desktop;
using BendCalc.Desktop.Presentation;

internal static partial class Program
{
    static void OnboardingWindowChecks(Window main)
    {
        var active = (Workspace)main.DataContext;
        var model = active.Drawing.Model;
        var dirty = active.IsDirty;
        var practice = new OnboardingWindow { Owner = main, ShowActivated = false };
        practice.Show();
        try
        {
            Pump(practice);
            var primary = (Button)practice.FindName("Primary");
            var feedback = (TextBlock)practice.FindName("Feedback");
            string Step() => ((TextBlock)practice.FindName("Progress")).Text;
            void Click() { primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(practice); }
            Check(Step() == "Шаг 1 из 3" && primary.IsDefault, "Training welcome is not actionable");
            Capture(practice, "tutorial-start");
            Click();
            Check(Step() == "Шаг 2 из 3", "Practice is not reachable");
            Click();
            Check(feedback.Text.Contains("диаметр прутка", StringComparison.OrdinalIgnoreCase), "Missing input feedback");
            ((TextBox)practice.FindName("Diameter")).Text = "6";
            ((TextBox)practice.FindName("Radius")).Text = "3";
            ((TextBox)practice.FindName("Leg")).Text = "50";
            ((TextBox)practice.FindName("Bridge")).Text = "80";
            practice.Width = 395;
            practice.Height = 360;
            Pump(practice);
            Check(primary.IsVisible, "Primary action not visible at a narrow size");
            Capture(practice, "tutorial-input-narrow");
            Click();
            Check(Step() == "Шаг 3 из 3" && feedback.Text.Contains("198,8496 мм", StringComparison.Ordinal),
                "The exercise did not show its control result");
            Check(ReferenceEquals(active.Drawing.Model, model) && active.IsDirty == dirty,
                "Training dirtied or replaced the active project");
            Capture(practice, "tutorial-result");
        }
        finally { practice.Close(); }
    }
}
