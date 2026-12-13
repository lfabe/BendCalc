using System.Collections.Immutable;
using System.Globalization;
using BendCalc.Application;
using BendCalc.Calculations;
using BendCalc.Geometry;

namespace BendCalc.Desktop.Presentation;

public sealed class BatchCell(BatchRow row, BatchColumn column) : Observable
{
    public string Text
    {
        get => row.Raw(column.Key);
        set { if (value != null && value != Text) row.Edit(column.Key, value); }
    }
    public string Origin => row.Origin(column.Key);
    public string Display => Text.Length > 0 ? Text : "↳ " + row.Common(column.Key);
    internal void Refresh() => Changed(string.Empty);
}

public sealed class BatchRow : Observable
{
    private readonly BatchWorkspace owner;
    private bool marked;
    internal BatchInput Item { get; private set; }
    internal int Position { get; }
    internal string SectionDescription { get; private set; } = "";
    private BatchCutCandidate? candidate;
    internal BatchCutCandidate CutCandidate => candidate ??= BatchCutCandidate.Read(this, owner.Pattern);
    public Guid Uid => Item.Uid;
    public bool Checked
    {
        get => marked;
        set { if (marked == value) return; marked = value; Changed(); owner.MarkChanged(); }
    }
    public string Designation { get => Item.Designation; set => Edit("$designation", value); }
    public string Number { get => Item.Number; set => Edit("$number", value); }
    public string Name { get => Item.Name; set => Edit("$name", value); }
    public string Note { get => Item.Note; set => Edit("$note", value); }
    public string Quantity { get => Item.Quantity; set => Edit("$quantity", value); }
    public IReadOnlyList<BatchCell> Cells { get; }
    public Drawing Drawing { get; private set; } = null!;
    public BlankResult? Blank { get; private set; }
    public IReadOnlyList<Notice> Notices { get; private set; } = [];
    public IReadOnlyDictionary<string, double> Resolved { get; private set; } = ImmutableDictionary<string, double>.Empty;
    public bool IsValid => Drawing.IsValid && Blank is { BlankLengthMm: > 0, Status: CalculationStatus.Geometric or CalculationStatus.Profiled };
    public string Status => !IsValid ? "Ошибка" : Blank?.Status == CalculationStatus.Profiled ? "По профилю" : "Геометрия";
    public string Length => IsValid ? owner.Units.Show(Blank!.BlankLengthMm) : "—";
    public string Mass => IsValid ? owner.Units.Show(Blank?.BlankMassKg, "кг") : "—";
    internal void UpdateFormat()
    {
        Drawing.SetFormat(owner.Units);
        Changed(nameof(Length)); Changed(nameof(Mass)); Changed(nameof(ResultSummary));
    }
    public string Summary => $"Строка {Position + 1} · {Designation} {Number} · {Status}";
    public string ResultSummary => !IsValid
        ? "Заготовка не рассчитана."
        : $"Припуски: {owner.Units.Show(Blank!.AllowanceTotalMm)} · поправка не учтена. " +
          $"Заготовка: {Length} · масса: {(Mass == "—" ? "нет данных" : Mass)} · {Quantity} шт.";
    public string Sources => string.Join(Environment.NewLine, owner.Columns.Select(f => Origin(f.Key)));
    public string Details => string.Join(Environment.NewLine, Notices.Select(d => d.Caption));
    public string Raw(string key) => Item.Overrides.GetValueOrDefault(key) ?? "";
    internal string Common(string key) => owner.Pattern.Common.GetValueOrDefault(key) ?? "";
    public string Origin(string key)
    {
        bool local = Item.Overrides.TryGetValue(key, out var expression);
        var value = Resolved.TryGetValue(key, out var v) ? Numbers.Display(v, 8) : "—";
        return $"{key} · {(local ? "строка" : "общее")}: {expression ?? Common(key)} → {value} {owner.Unit(key)}";
    }

    internal BatchRow(BatchWorkspace parent, BatchInput item, int index)
    {
        owner = parent;
        Item = item;
        Position = index;
        Cells = parent.Columns.Select(c => new BatchCell(this, c)).ToArray();
        Evaluate();
    }
    public void Edit(string key, string text)
    {
        if (text == null || text.Length > 512 || !owner.IsTarget(key)) return;
        var updated = Item.With(key, text);
        if (updated == Item || !owner.Edit(this, updated)) return;
        Item = updated;
        candidate = null;
        if (key is "$designation" or "$name" or "$note" or "$number") Changed(string.Empty);
        else Evaluate();
        owner.RowUpdated();
    }

    internal void Evaluate()
    {
        var source = owner.Pattern;
        var columns = owner.Columns;
        var issues = new List<Notice>();
        Blank = null;
        candidate = null;
        SectionDescription = "";
        var evaluation = owner.Expressions.Evaluate(owner.CommonExpressions,
            columns.Where(c => Item.Overrides.ContainsKey(c.Key)).Select(c => c.Expression(Item.Overrides[c.Key])).ToArray());
        Resolved = evaluation.Values.ToDictionary(p => p.Key, p => p.Value.Dimension == UnitDimension.Angle
            ? double.RadiansToDegrees(p.Value.Magnitude) : p.Value.Magnitude, StringComparer.Ordinal);
        foreach (var d in evaluation.Diagnostics)
            issues.Add(new(d.Code, d.Field, d.Message, "Проверьте зависимости, размерность и единицы."));
        if (!int.TryParse(Item.Quantity.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 1)
            issues.Add(new("BC-002", "Количество", "Требуется положительное целое количество.", "Укажите число штук."));
        if (issues.Count > 0)
        {
            Drawing = new Drawing(null, issues, []);
            Finish(issues);
            return;
        }
        string V(string key) => Numbers.Raw(Resolved[key]);
        var shape = source.Shape;
        var placement = shape.Placement.SetItem("size", V(BatchPattern.SizeKey(shape)));
        if (shape.Section == SectionKind.Rectangle) placement = placement.SetItem("height", V("c"));
        if (shape.Section != SectionKind.Round) placement = placement.SetItem("orientation", V("gamma"));
        var parameters = shape.Parameters.Keys.ToImmutableDictionary(k => k, V);
        var inputs = columns.Where(c => parameters.ContainsKey(c.Key)).Select(c =>
            new Field(c.Key, c.Label, c.Unit, () => parameters[c.Key], v => Edit(c.Key, v))).ToArray();
        var resolved = shape with { Parameters = parameters, Placement = placement };
        Drawing = GeometryPresenter.Evaluate(owner.Geometry, resolved, inputs, []);
        if (Drawing.IsValid)
        {
            var blank = source.Blank with
            {
                Wall = source.Blank.Tube ? V("wall") : source.Blank.Wall,
                Rows = source.Blank.Rows.Select((row, i) => row with { Length = V($"a{i + 1}") }).ToImmutableArray()
            };
            var result = BlankWorkspace.EvaluateBatch(blank, resolved, Drawing);
            Blank = result.Result;
            SectionDescription = result.Section;
            issues.AddRange(result.Diagnostics);
        }
        else issues.AddRange(Drawing.Diagnostics);
        Finish(issues);
    }
    private void Finish(List<Notice> issues)
    {
        Notices = issues;
        Drawing.SetFormat(owner.Units);
        foreach (var cell in Cells) cell.Refresh();
        Changed(string.Empty);
    }
}
