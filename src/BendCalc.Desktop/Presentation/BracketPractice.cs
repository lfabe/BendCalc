using BendCalc.Geometry;

namespace BendCalc.Desktop.Presentation;

internal sealed record PracticeResult(bool Completed, int Field, double? Length, double? Arcs, string Message);

/// <summary>Runs the same geometry engine as the desktop. Does not own or modify a working project.</summary>
internal sealed class BracketPractice
{
    private readonly GeometryBuilder engine = new();

    public PracticeResult Submit(string diameter, string radius, string leg, string bridge)
    {
        string[] inputs = [diameter, radius, leg, bridge];
        string[] labels = ["диаметр прутка", "внутренний радиус", "длина ножки", "длина перемычки"];
        double[] expected = [6, 3, 50, 80];
        double[] values = new double[inputs.Length];
        for (var i = 0; i < inputs.Length; i++)
        {
            if (Numbers.Parse(inputs[i]) is not double value || value <= 0)
                return new(false, i, null, null, $"Поле «{labels[i]}»: введите число больше нуля.");
            values[i] = value;
        }

        var outcome = engine.Build(new TemplateRequest("GEO-T03",
            new Dictionary<string, double> { ["Rin"] = values[1], ["H"] = values[2], ["B"] = values[3] },
            Section.Round(values[0])));
        var different = -1;
        for (var i = 0; i < values.Length; i++)
            if (values[i] != expected[i]) { different = i; break; }

        if (!outcome.IsValid || outcome.Model is not { } model)
        {
            var issue = outcome.Diagnostics.FirstOrDefault();
            var problem = issue is null ? "Геометрия не построена." : $"{issue.Code}. {issue.Message}";
            return new(false, different, null, null, problem + " Сверьте размеры с заданием.");
        }
        if (different >= 0)
            return new(false, different, model.Length, model.ArcLength,
                $"Осевая длина по вашему вводу: {Numbers.Display(model.Length)} мм. " +
                $"Для учебной скобы укажите {Numbers.Display(expected[different])} мм в поле «{labels[different]}».");
        return new(true, -1, model.Length, model.ArcLength, "");
    }
}
