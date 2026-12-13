using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop;

public partial class OnboardingWindow : Window
{
    private readonly BracketPractice practice = new();
    private int step;

    public OnboardingWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        ShowStep(0);
        Loaded += (_, _) => Primary.Focus();
    }

    internal static void OfferFirstRun(Window owner)
    {
        var state = new OnboardingState();
        if (!state.HasSeen)
        {
            Run(owner);
            state.TryRemember();
        }
    }

    internal static void Run(Window owner) => new OnboardingWindow { Owner = owner }.ShowDialog();

    private void ShowStep(int next)
    {
        step = next;
        Progress.Text = $"Шаг {step + 1} из 3";
        Feedback.Text = "";
        Inputs.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Exit.Visibility = step < 2 ? Visibility.Visible : Visibility.Collapsed;
        Exit.Content = step == 0 ? "Пропустить" : "Выйти из обучения";
        (StepTitle.Text, Intro.Text, Primary.Content) = step switch
        {
            0 => ("Рассчитайте первую деталь",
                  "Попробуйте расчёт П-образной скобы с двумя гибами по 90°. Введите четыре размера и проверьте результат. Рабочий проект останется без изменений.\n\nЧтобы вернуться к примеру позже, выберите «Пройти обучение» в справке.",
                  "Начать"),
            1 => ("Введите размеры скобы",
                  "Размеры заданы по касаниям. Ножку измеряют от торца до касания с дугой, перемычку — между касаниями. Введите значения, указанные рядом с полями.",
                  "Рассчитать"),
            _ => ("Пример пройден",
                  "Длина оси складывается из трёх прямых и двух дуг. Припуски в эту длину не входят. В рабочем проекте их задают отдельно на вкладке «Заготовка и масса».\n\nНажмите F1, чтобы открыть руководство. В проекте F1 открывает подсказку по текущему полю или разделу.",
                  "Готово")
        };
        if (step == 1) Diameter.Focus();
        else if (IsLoaded) Primary.Focus();
    }

    private void Advance(object sender, RoutedEventArgs e)
    {
        if (step == 0) { ShowStep(1); return; }
        if (step == 2) { Close(); return; }

        var result = practice.Submit(Diameter.Text, Radius.Text, Leg.Text, Bridge.Text);
        if (result.Completed && result.Length is { } length)
        {
            ShowStep(2);
            ShowFeedback($"Осевая длина: {Numbers.Display(length)} мм = 180 мм прямых + {Numbers.Display(result.Arcs ?? 0)} мм дуг.");
            return;
        }
        ShowFeedback(result.Message);
        if (result.Field is >= 0 and < 4)
        {
            TextBox[] fields = [Diameter, Radius, Leg, Bridge];
            fields[result.Field].Focus();
            fields[result.Field].SelectAll();
        }
    }

    private void OnInput(object sender, TextChangedEventArgs e)
    {
        if (step == 1) ShowFeedback("");
    }

    private void ShowFeedback(string message)
    {
        Feedback.Text = message;
        if (message.Length > 0)
            UIElementAutomationPeer.FromElement(Feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None) { OpenGuide(sender, e); e.Handled = true; }
        else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
    }

    private void OpenGuide(object sender, RoutedEventArgs e) => HelpWindow.OpenTopic(this, "tutorial");
}
