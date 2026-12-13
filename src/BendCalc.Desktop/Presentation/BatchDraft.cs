using System.Collections.Immutable;
using BendCalc.Application;
using BendCalc.Geometry;

namespace BendCalc.Desktop.Presentation;

public sealed record BatchColumn(string Key, string Label, string Unit)
{
    public string Header => $"{Key}, {Unit}";
    internal UnitDimension Dimension => Unit == "°" ? UnitDimension.Angle : UnitDimension.Length;
    internal ExpressionField Expression(string text)
    {
        // Only a complete number may borrow its editor's unit. Expressions must be dimensional.
        string literal = Numbers.Parse(text) != null ? text.Trim() + (Unit == "°" ? " deg" : " mm") : text;
        return new(Key, literal, Dimension);
    }
}

internal sealed record BatchPattern(PartDraft Shape, BlankDraft Blank, ImmutableDictionary<string, string> Common)
{
    public static BatchPattern New(PartDraft part, BlankDraft blank)
    {
        if (part.Id == null || blank.UseCorrection)
            throw new InvalidOperationException("Для ведомости выберите каталог и отключите одиночную поправку.");
        if (blank.Rows.Length > 32) throw new InvalidOperationException("В ведомости доступно до 32 отдельных припусков.");
        var map = part.Parameters.ToBuilder();
        map[SizeKey(part)] = part.Placement["size"];
        if (part.Section == SectionKind.Rectangle) map["c"] = part.Placement["height"];
        if (part.Section != SectionKind.Round) map["gamma"] = part.Placement["orientation"];
        if (blank.Tube) map["wall"] = blank.Wall;
        for (int i = 0; i < blank.Rows.Length; i++) map["a" + (i + 1)] = blank.Rows[i].Length;
        return new(part, blank, map.ToImmutable());
    }
    internal static string SizeKey(PartDraft d) => d.Section switch
    {
        SectionKind.Rectangle => "b", SectionKind.Hexagon => "s", _ => "d"
    };
    internal IReadOnlyList<BatchColumn> Columns()
    {
        var layout = TemplateCatalog.All.Single(f => f.Id == Shape.Id).Layouts.Single(l =>
            l.Basis == Shape.Basis && l.Variant == Shape.Variant);
        var list = new List<BatchColumn>();
        foreach (var field in layout.Fields)
        {
            string name = field.Keys.Single(Shape.Parameters.ContainsKey);
            list.Add(new(name, Labels.Name(name), field.Unit == "deg" ? "°" : "мм"));
        }
        var size = SizeKey(Shape);
        list.Add(new(size, size switch { "d" => "d · Диаметр", "b" => "b · Ширина", _ => "s · Под ключ" }, "мм"));
        if (Shape.Section == SectionKind.Rectangle) list.Add(new("c", "c · Высота сечения", "мм"));
        if (Shape.Section != SectionKind.Round) list.Add(new("gamma", "gamma · Ориентация", "°"));
        if (Blank.Tube) list.Add(new("wall", "wall · Стенка", "мм"));
        for (int i = 0; i < Blank.Rows.Length; ++i)
            list.Add(new($"a{i + 1}", $"a{i + 1} · {Blank.Rows[i].Purpose} ({Blank.Rows[i].Id})", "мм"));
        return list;
    }
}

internal sealed record BatchInput(Guid Uid, string Designation, string Number, string Name, string Note, string Quantity,
    ImmutableDictionary<string, string> Overrides)
{
    public static BatchInput New() => new(Guid.NewGuid(), "", "", "", "", "1", ImmutableDictionary<string, string>.Empty);
    public BatchInput With(string key, string value) => key switch
    {
        "$designation" => this with { Designation = value },
        "$number" => this with { Number = value },
        "$name" => this with { Name = value },
        "$note" => this with { Note = value },
        "$quantity" => this with { Quantity = value },
        _ => this with { Overrides = value.Length == 0 ? Overrides.Remove(key) : Overrides.SetItem(key, value) }
    };
}

public sealed record BatchView(string Name, string Query, string Status);
internal sealed record NamedPattern(string Name, BatchPattern Template);
internal sealed record BatchDraft(BatchPattern Template, ImmutableArray<BatchInput> Rows,
    ImmutableArray<NamedPattern> Patterns, ImmutableArray<BatchView> Views)
{
    public static BatchDraft Empty { get; } = new(BatchPattern.New(
        PartDraft.New(TemplateCatalog.All.Single(t => t.Id == "GEO-T03")), BlankDraft.Empty), [], [], []);

    public void Validate(Action<PartDraft> validateGeometry)
    {
        static bool Ok(string? value, int limit = 512) => value != null && value.Length <= limit &&
            !value.Any(c => char.IsControl(c) && c is not ('\t' or '\n' or '\r'));
        static FormatException Fault() => new("Неверный формат ведомости исполнений.");
        void Pattern(BatchPattern pattern)
        {
            if (pattern.Shape.Id is null || pattern.Blank.UseCorrection || pattern.Blank.Rows.IsDefault ||
                pattern.Blank.Rows.Length > 32) throw Fault();
            validateGeometry(pattern.Shape);
            pattern.Blank.Validate();
            var columns = pattern.Columns();
            if (pattern.Common.Count != columns.Count ||
                columns.Any(c => !pattern.Common.TryGetValue(c.Key, out var input) || !Ok(input))) throw Fault();
        }
        Pattern(Template);
        if (Rows.IsDefault || Views.IsDefault || Patterns.IsDefault || Rows.Length > BatchWorkspace.MaximumRows ||
            Views.Length > 32 || Patterns.Length > 32) throw Fault();
        var ids = new HashSet<Guid>();
        foreach (var row in Rows)
            if (row == null || row.Uid == Guid.Empty || !ids.Add(row.Uid) || !Ok(row.Designation) || !Ok(row.Number)
                || !Ok(row.Name) || !Ok(row.Note) || !Ok(row.Quantity) || row.Overrides.Any(x =>
                    !Template.Common.ContainsKey(x.Key) || string.IsNullOrEmpty(x.Value) || !Ok(x.Value))) throw Fault();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Patterns)
        {
            if (item == null || !Ok(item.Name, 64) || !used.Add(item.Name)) throw Fault();
            Pattern(item.Template);
        }
        used.Clear();
        foreach (var v in Views)
            if (v == null || !Ok(v.Name, 64) || !used.Add(v.Name) || !Ok(v.Query) ||
                v.Status is not ("all" or "valid" or "invalid" or "warnings")) throw Fault();
    }
}
