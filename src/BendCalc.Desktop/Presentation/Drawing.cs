using BendCalc.Geometry;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public sealed record Notice(string Code, string Target, string Reason, string Hint)
{
    public string Caption => $"{Code} · {Target} · {Reason}";
    public string FullText => Caption + Environment.NewLine + Hint;
}

public sealed record Dimension(Field Input, IReadOnlyList<string> Ids);
public sealed record Term(string Id, string Title, string Formula, string Value, string Coordinates, string Detail);

/// <summary>Presentation of engine values. None of the strings are parsed back as results.</summary>
public sealed class Drawing : Observable
{
    public GeometryModel? Model { get; }
    public IReadOnlyList<Notice> Diagnostics { get; }
    public IReadOnlyList<Dimension> Dimensions { get; }
    private IReadOnlyList<Term>? terms;
    public IReadOnlyList<Term> Terms => terms ??= BuildTerms();
    internal OutputFormat Units { get; private set; } = OutputFormat.Default;
    internal void SetFormat(OutputFormat format)
    {
        if (Units == format) return;
        Units = format;
        terms = null;
        Changed(string.Empty);
    }
    public bool IsPartial => Model?.IsPartial == true;
    public bool HasError => Model is null;
    public bool IsValid => Model != null;
    public string Status => HasError ? "Расчёт недействителен"
        : IsPartial ? "Частичный расчёт" : "Геометрическая длина";
    public string Length => Units.Show(Model?.Length);
    public string Exact => Model is null ? "" : Raw(Model.Length) + " мм";
    public string Partial => Model is null || !Model.IsPartial ? "" :
        $"Включённые участки: {Units.Show(Model.IncludedLength)}. Это не длина заготовки.";
    public string Summary => Model is null ? "" :
        $"L = ΣLпр + Σ(Rоси × |θ|) · Прямые {Units.Show(Model.StraightLength)} · Дуги {Units.Show(Model.ArcLength)} · Итог {Length}";
    public string Bounds => Model is null ? "" :
        $"Габариты по оси: {Box(Model.AxisBounds)}   ·   По материалу: {Box(Model.MaterialBounds)}";
    public string Limit => Model is null ? "" :
        "По оси, без припусков. Технологическая поправка не учтена.";
    public string AccessibleSummary => HasError ? string.Join("; ", Diagnostics.Select(x => x.Caption)) :
        $"{Status}. Длина цепочки {Length}. {Partial} {Bounds}";

    internal Drawing(GeometryModel? model, IReadOnlyList<Notice> issues, IReadOnlyList<Dimension> dimensions)
    {
        Model = model;
        Diagnostics = issues;
        Dimensions = dimensions;
    }

    private IReadOnlyList<Term> BuildTerms()
    {
        var model = Model;
        return model is null ? [] : model.Segments.Select((s, index) =>
        {
            string title = s.Id + (s.IsArc ? " · дуга" : " · прямая");
            if (!string.IsNullOrWhiteSpace(s.Label)) title += $" ({s.Label})";
            if (!s.Included) title += " · исключён";
            var detail = s.IsArc ?
                $"Центр {Coord(s.Center!.Value)} мм. Поворот {Units.Angle(s.SweepRadians).ForScreen()}. " +
                $"R оси {Units.Show(s.Radius)}, слева {Units.Show(model.LeftBoundary[index].Radius)}, " +
                $"справа {Units.Show(model.RightBoundary[index].Radius)}." : "";
            var formula = s.IsArc
                ? $"{Display(s.Radius!.Value)} мм × |{Display(s.SweepRadians, 8)} рад|"
                : $"L = {Display(s.Length)} мм";
            return new Term(s.Id, title, formula, Units.Show(s.Length),
                $"{Coord(s.Start)} → {Coord(s.End)} мм", detail);
        }).ToArray();
    }
    private string Box(Bounds2 bounds) => $"{Units.Show(bounds.Width)} × {Units.Show(bounds.Height)}";
    private static string Coord(Point2 p) => $"({Display(p.X)}; {Display(p.Y)})";
}

internal static class GeometryPresenter
{
    internal static Section ReadSection(PartDraft d, Func<string, string, string?, bool, double> read)
    {
        var size = read("Сечение", d.Placement["size"], null, false);
        var orientation = d.Section == SectionKind.Round ? 0 :
            double.DegreesToRadians(read("Ориентация сечения", d.Placement["orientation"], null, true));
        return d.Section switch
        {
            SectionKind.Rectangle => Section.Rectangle(size, read("Высота сечения", d.Placement["height"], null, false), orientation),
            SectionKind.Hexagon => Section.Hexagon(size, orientation),
            _ => Section.Round(size)
        };
    }

    public static Drawing Evaluate(IGeometryBuilder engine, PartDraft d, IReadOnlyList<Field> inputs, IReadOnlyList<ChainLink> links)
    {
        List<Notice> issues = [];
        double Read(string id, string text, string? label = null, bool angleOrRadius = false)
        {
            if (Parse(text) is double value) return value;
            bool blank = string.IsNullOrWhiteSpace(text);
            issues.Add(new(blank ? "BC-001" : angleOrRadius ? "BC-003" : "BC-002", label ?? id,
                blank ? "Нет значения." : "Незавершённое или неверное число.",
                "Введите число без разделителей тысяч. Допустимы запятая и точка."));
            return double.NaN;
        }

        var anchor = new Point2(Read("X", d.Placement["x"]), Read("Y", d.Placement["y"]));
        var angle = double.DegreesToRadians(Read("ψ", d.Placement["heading"], angleOrRadius: true));
        var section = ReadSection(d, Read);
        List<Dimension> dimensions = [];
        GeometryOutcome outcome;
        if (d.Id is string id)
        {
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var f in inputs)
            {
                values.Add(f.Key, Read(f.Key, f.Text, f.Label, f.Key.StartsWith('R') || f.Unit == "°"));
                dimensions.Add(new(f, TemplateProjector.LinkedSegments(id, f.Key)));
            }
            if (issues.Count != 0) return new(null, issues, []);
            outcome = engine.Build(new TemplateRequest(id, values, section, d.Basis, d.Variant,
                d.Version, anchor, angle, d.Mirror, d.Reverse));
        }
        else
        {
            List<ChainElement> elements = [];
            foreach (var link in links)
            {
                var x = Read(link.Id, link.Size.Text, link.Caption, link.IsArc);
                dimensions.Add(new(link.Size, [link.Id]));
                if (link.Sweep is { } turn)
                {
                    var sweep = double.DegreesToRadians(Read(turn.Key, turn.Text, link.Caption + " · поворот", true));
                    elements.Add(new Arc(link.Id, x, sweep, Enum.Parse<RadiusBasis>(link.Basis), link.Label, link.Included));
                    dimensions.Add(new(turn, [link.Id]));
                }
                else elements.Add(new Straight(link.Id, x, link.Label, link.Included));
            }
            if (issues.Count != 0) return new(null, issues, []);
            outcome = engine.Build(new ChainRequest(elements, section, anchor, angle, d.Mirror, d.Reverse, d.Closed));
        }
        foreach (var diagnostic in outcome.Diagnostics)
            issues.Add(new(diagnostic.Code, diagnostic.Target, diagnostic.Message, diagnostic.Hint));
        if (!outcome.IsValid || outcome.Model is not { } model) return new(null, issues, []);
        if (d.Source is { Partial: true } source)
        {
            model = model with { IsPartial = true };
            issues.Add(new("BC-015", "DXF", $"При импорте исключено объектов: {source.Omitted.Length}.",
                "Даже после правки цепочки это не полный расчёт. Импортируйте исправленный источник заново."));
        }
        return new(model, issues, dimensions);
    }
}
