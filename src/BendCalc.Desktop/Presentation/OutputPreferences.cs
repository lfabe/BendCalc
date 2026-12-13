using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Presentation;

/// <summary>A private dialog draft. Changes are committed to a project only on acceptance.</summary>
public sealed class OutputPreferences : Observable
{
    public OutputFormat Value { get; private set; }
    public OutputPreferences(OutputFormat initial)
    {
        initial.Validate();
        Value = initial;
    }
    public IReadOnlyList<Choice> Lengths { get; } = [
        new(nameof(OutputLengthUnit.Millimeter), "Миллиметры · мм"),
        new(nameof(OutputLengthUnit.Centimeter), "Сантиметры · см"),
        new(nameof(OutputLengthUnit.Inch), "Дюймы")];
    public IReadOnlyList<Choice> Angles { get; } = [
        new(nameof(OutputAngleUnit.Degree), "Градусы · °"), new(nameof(OutputAngleUnit.Radian), "Радианы · рад")];
    public IReadOnlyList<Choice> Masses { get; } = [
        new(nameof(OutputMassUnit.Kilogram), "Килограммы · кг"), new(nameof(OutputMassUnit.Gram), "Граммы · г")];
    public IReadOnlyList<Choice> Separators { get; } = [
        new(nameof(OutputSeparator.Comma), "Запятая · 1,25"), new(nameof(OutputSeparator.Point), "Точка · 1.25")];
    public IReadOnlyList<int> Places { get; } = Enumerable.Range(0, OutputFormat.MaxPlaces + 1).ToArray();
    public string Length
    {
        get => Value.LengthUnit.ToString();
        set { if (Lengths.Any(c => c.Key == value)) Edit(Value with { LengthUnit = Enum.Parse<OutputLengthUnit>(value) }); }
    }
    public string Angle
    {
        get => Value.AngleUnit.ToString();
        set { if (Angles.Any(c => c.Key == value)) Edit(Value with { AngleUnit = Enum.Parse<OutputAngleUnit>(value) }); }
    }
    public string Mass
    {
        get => Value.MassUnit.ToString();
        set { if (Masses.Any(c => c.Key == value)) Edit(Value with { MassUnit = Enum.Parse<OutputMassUnit>(value) }); }
    }
    public string Separator
    {
        get => Value.Separator.ToString();
        set { if (Separators.Any(c => c.Key == value)) Edit(Value with { Separator = Enum.Parse<OutputSeparator>(value) }); }
    }
    public int Digits
    {
        get => Value.DecimalPlaces;
        set { if (Places.Contains(value)) Edit(Value with { DecimalPlaces = value }); }
    }
    public string Preview => $"25,4 мм → {Value.Length(25.4).ForScreen()}\n" +
        $"90° → {Value.Angle(Math.PI / 2).ForScreen()}\n250 мм² → {Value.Area(250).ForScreen()}\n" +
        $"0,125 кг → {Value.Mass(.125).ForScreen()}";
    public void Reset() => Edit(OutputFormat.Default);
    private void Edit(OutputFormat next)
    {
        if (next == Value) return;
        next.Validate();
        Value = next;
        Changed(string.Empty);
    }
}

internal static class OutputText
{
    // Keep the fact that a non-zero value has a sign, even at coarse display precision.
    internal static string ForScreen(this OutputReading r) =>
        r.RoundedValue == 0 && r.ConvertedValue is double c && c != 0
            ? r.Display + (c < 0 ? " (< 0)" : " (> 0)") : r.Display;

    internal static OutputReading Read(this OutputFormat f, double value, string unit) => unit switch
    {
        "мм" => f.Length(value), "мм²" => f.Area(value), "кг" => f.Mass(value),
        "рад" => f.Angle(value), "°" => f.Angle(double.DegreesToRadians(value)),
        "шт." => (f with { DecimalPlaces = 0 }).Scalar(value, unit),
        _ => f.Scalar(value, unit == "1" ? "" : unit)
    };
    internal static string Show(this OutputFormat f, double? value, string unit = "мм") =>
        value is double n ? f.Read(n, unit).ForScreen() : "—";

    internal static string Caption(this OutputFormat f) =>
        $"{f.Length(0).Unit} · {f.Angle(0).Unit} · {f.Mass(0).Unit} · {f.DecimalPlaces} зн.";
    internal static ReportItem Explanation(this OutputFormat f) => new("Формат итогов",
        f.Caption() + (f.Separator == OutputSeparator.Comma ? " · запятая." : " · точка.") +
        " Округлённые значения только для отображения, при равенстве выбирается чётное. " +
        "Это не производственный шаг и не допуск. Ввод и формулы используют исходные единицы.");
    internal static void AppendView(this ICollection<ReportItem> items, string label, OutputReading? reading)
    {
        if (reading != null) items.Add(new("Отображение · " + label, reading.ForScreen()));
    }
}

public sealed partial class Workspace
{
    public OutputFormat DisplayUnits => state.Presentation ?? OutputFormat.Default;
    public string OutputCaption => "Вывод: " + DisplayUnits.Caption() + "…";

    public void ChooseOutput(OutputFormat value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        if (value == DisplayUnits) return;
        Record(state with { Presentation = value });
        RefreshPresentation();
    }

    private void SynchronizeUnits()
    {
        Blank.SetFormat(DisplayUnits);
        Spatial.SetFormat(DisplayUnits);
        Batch.SetFormat(DisplayUnits);
    }
    private void RefreshPresentation()
    {
        SynchronizeUnits();
        Drawing.SetFormat(DisplayUnits);
        Evaluation = Evaluation.WithFormat(DisplayUnits);
        Changed(nameof(Evaluation)); Changed(nameof(DisplayUnits)); Changed(nameof(OutputCaption));
        HeaderChanged();
    }
}
