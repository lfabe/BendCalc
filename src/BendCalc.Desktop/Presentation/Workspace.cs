using System.Collections.Immutable;
using System.IO;
using BendCalc.Calculations;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Projects;
using BendCalc.Infrastructure.Export;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

internal sealed record WorkspaceData(PartDraft Part, string SelectedTool,
    ImmutableDictionary<string, MethodDraft> Tools, CutDraft? Cut = null, BlankDraft? Blank = null, BatchDraft? Batch = null,
    ReportIdentity? Identity = null, TubeDraft? Tube = null, OutputFormat? Presentation = null)
{
    internal static WorkspaceData Initial() => new(
        PartDraft.New(TemplateCatalog.All.Single(f => f.Id == "GEO-T03")),
        CalculationMethods.SheetK.Id, ImmutableDictionary<string, MethodDraft>.Empty, Presentation: OutputFormat.Default);
}

public sealed partial class Workspace : Observable
{
    private readonly IGeometryBuilder engine;
    private readonly ProjectStore store;
    private readonly List<WorkspaceData> undo = [], redo = [];
    private WorkspaceData state = WorkspaceData.Initial();
    private WorkspaceData? saved;
    private PartDraft Part => state.Part;
    public TubeWorkspace Spatial { get; }
    public BatchWorkspace Batch { get; }
    public BlankWorkspace Blank { get; }
    public CuttingWorkspace Cutting { get; }
    public Drawing Drawing { get; private set; } = null!;
    public bool IsDirty => !ReferenceEquals(state, saved);
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public string Title => $"{(IsDirty ? "* " : "")}{Path.GetFileName(path) ?? "Новый проект"} · BendCalc";
    public IReadOnlyList<TemplateInfo> Catalog => TemplateCatalog.All;
    public bool IsChain => Part.Id is null;
    public bool IsTemplate => Part.Id is not null;
    public string FormName => SelectedForm?.Name ?? "Конструктор цепочки";
    public string FormVersion => $"{Part.Id ?? "Цепочка"} · {Part.Version}";
    public TemplateInfo? SelectedForm
    {
        get => Catalog.FirstOrDefault(x => x.Id == Part.Id);
        set { if (value is not null && value.Id != Part.Id) SelectForm(value.Id); }
    }
    public IReadOnlyList<LayoutChoice> Layouts { get; private set; } = [];
    public LayoutChoice? SelectedLayout
    {
        get => Layouts.FirstOrDefault(x => x.Basis == Part.Basis && x.Variant == Part.Variant);
        set { if (value is not null && value != SelectedLayout && Layouts.Contains(value)) Rebase(value); }
    }
    public IReadOnlyList<Field> Dimensions { get; private set; } = [];
    public IReadOnlyList<ChainLink> Links { get; private set; } = [];
    public IReadOnlyList<Field> SectionFields { get; private set; } = [];
    public IReadOnlyList<Field> PositionFields { get; private set; } = [];
    public IReadOnlyList<Choice> SectionOptions { get; } =
        [new("Round", "Круглое"), new("Rectangle", "Прямоугольное"), new("Hexagon", "Шестигранное")];
    public string SectionName
    {
        get => Part.Section.ToString();
        set
        {
            if (Enum.TryParse<SectionKind>(value, out var section) && Part.Section != section)
                ChangePart(Part with { Section = section,
                    Placement = Part.Placement.SetItem("size", "").SetItem("height", "").SetItem("orientation", "") });
        }
    }
    public bool Mirror { get => Part.Mirror; set { if (Part.Mirror != value) ChangePart(Part with { Mirror = value }); } }
    public bool Reverse { get => Part.Reverse; set { if (Part.Reverse != value) ChangePart(Part with { Reverse = value }); } }
    public bool Closed { get => Part.Closed; set { if (IsChain && Part.Closed != value) ChangePart(Part with { Closed = value }); } }
    public bool CanAdd => IsChain && Part.Links.Length < GeometryBuilder.MaxElements;

    public Workspace() : this(new GeometryBuilder(), new ProjectStore()) { }
    public Workspace(IGeometryBuilder builder, ProjectStore projectStore)
    {
        Spatial = new TubeWorkspace(draft =>
        {
            Record(state with { Tube = draft });
            HeaderChanged();
        });
        Batch = new BatchWorkspace(builder, draft =>
        {
            Record(state with { Batch = draft });
            HeaderChanged();
        });
        Blank = new BlankWorkspace(draft =>
        {
            Record(state with { Blank = draft });
            HeaderChanged();
        });
        Cutting = new CuttingWorkspace(Batch, draft =>
        {
            Record(state with { Cut = draft });
            HeaderChanged();
        });
        Batch.Recalculated += Cutting.CheckSources;
        engine = builder;
        store = projectStore;
        saved = state;
        Refresh();
    }

    public void SelectForm(string id)
    {
        if (Part.Id == id) return;
        ChangePart(PartDraft.New(Catalog.Single(x => x.Id == id)));
    }

    public void ResetPart() => ChangePart(PartDraft.New(SelectedForm ?? Catalog.Single(t => t.Id == "GEO-T03")));

    private void Rebase(LayoutChoice target, string? from = null, string? to = null)
    {
        var keys = Part.Parameters.Keys.Select(k => k == from ? to! : k).ToHashSet(StringComparer.Ordinal);
        var updated = ImmutableDictionary.CreateBuilder<string, string>();
        IReadOnlyDictionary<string, double>? projected = null;
        if (Drawing.Model is { } model && Part.Variant == target.Variant)
        {
            try { projected = TemplateProjector.Project(model, target.Layout, keys); }
            catch (ArgumentException) { /* Unrepresentable in this basis: request explicit input below. */ }
        }
        foreach (var field in target.Layout.Fields)
        {
            string key = field.Keys.FirstOrDefault(keys.Contains) ?? field.Keys[0];
            updated.Add(key, Part.Parameters.TryGetValue(key, out var raw) ? raw :
                projected != null && projected.TryGetValue(key, out var value) ? Raw(value) : "");
        }
        ChangePart(Part with { Basis = target.Basis, Variant = target.Variant, Parameters = updated.ToImmutable() });
    }

    public void EditAsChain()
    {
        if (IsChain || Drawing.Model is not { } model) return;
        var first = model.Segments[0];
        var placement = Part.Placement.SetItem("x", Raw(first.Start.X)).SetItem("y", Raw(first.Start.Y))
            .SetItem("heading", Raw(double.RadiansToDegrees(first.StartHeadingRadians)));
        var rows = model.Segments.Select(s => new LinkDraft(s.Id, s.Label ?? "", Raw(s.Radius ?? s.Length),
            s.IsArc ? Raw(double.RadiansToDegrees(s.SweepRadians)) : null, RadiusBasis.Axis, s.Included)).ToImmutableArray();
        ChangePart(Part with { Id = null, Basis = "tangent", Variant = null, Parameters = Part.Parameters.Clear(),
            Placement = placement, Mirror = false, Reverse = false, Links = rows });
    }

    public void AddLink(bool arc, string? after = null)
    {
        if (!CanAdd) return;
        var links = Part.Links;
        var row = new LinkDraft(FreeId(arc), "", "", arc ? "" : null, RadiusBasis.Axis, true);
        int index = after is null ? links.Length : Find(after) + 1;
        ChangePart(Part with { Links = links.Insert(index, row) });
    }
    public void CopyLink(string id)
    {
        int index = Find(id);
        if (!CanAdd || index < 0) return;
        var clone = Part.Links[index];
        ChangePart(Part with { Links = Part.Links.Insert(index + 1, clone with { Id = FreeId(clone.Sweep != null) }) });
    }
    public void RemoveLink(string id)
    {
        int index = Find(id);
        if (index >= 0) ChangePart(Part with { Links = Part.Links.RemoveAt(index) });
    }
    public void MoveLink(string id, int delta)
    {
        int index = Find(id), next = index + delta;
        if (index < 0 || next < 0 || next >= Part.Links.Length || index == next) return;
        ChangePart(Part with { Links = Part.Links.RemoveAt(index).Insert(next, Part.Links[index]) });
    }
    private int Find(string id)
    {
        for (int i = 0; i < Part.Links.Length; ++i) if (Part.Links[i].Id == id) return i;
        return -1;
    }
    private string FreeId(bool arc)
    {
        var taken = Part.Links.Select(x => x.Id).ToHashSet();
        for (int n = 1; ; n++)
        {
            var id = (arc ? "A" : "S") + n;
            if (!taken.Contains(id)) return id;
        }
    }
    private ChainLink BoundLink(LinkDraft row, int index) => new(index, () => row, next =>
    {
        if (index >= Part.Links.Length || Part.Links[index] != row) return;
        row = next;
        ChangePart(Part with { Links = Part.Links.SetItem(index, next) }, false);
    });

    private Field BoundParameter(TemplateField definition)
    {
        var key = definition.Keys.Single(Part.Parameters.ContainsKey);
        string text = Part.Parameters[key];
        return new(key, Labels.Name(key), definition.Unit == "deg" ? "°" : "мм", () => text, s =>
        {
            if (!Part.Parameters.ContainsKey(key)) return;
            text = s;
            ChangePart(Part with { Parameters = Part.Parameters.SetItem(key, s) }, false);
        }, definition.Keys.Select(k => new Choice(k, Labels.Name(k))).ToArray(),
            next => { if (SelectedLayout is { } layout) Rebase(layout, key, next); });
    }

    private Field Placement(string key, string name, string unit = "мм")
    {
        string text = Part.Placement[key];
        return new(key, name, unit, () => text, v =>
        {
            text = v;
            ChangePart(Part with { Placement = Part.Placement.SetItem(key, v) }, false);
        });
    }

    private void BuildEditors()
    {
        Layouts = SelectedForm?.Layouts.Select(x => new LayoutChoice(x)).ToArray() ?? [];
        Dimensions = SelectedLayout?.Layout.Fields.Select(BoundParameter).ToArray() ?? [];
        Links = Part.Links.Select(BoundLink).ToArray();
        var orientation = Placement("orientation", Part.Section == SectionKind.Hexagon
            ? "γ · Нормаль грани к нормали оси" : "γ · Ширина к нормали оси", "°");
        SectionFields = Part.Section switch
        {
            SectionKind.Rectangle => [Placement("size", "b · Ширина"), Placement("height", "c · Высота"), orientation],
            SectionKind.Hexagon => [Placement("size", "s · Под ключ"), orientation],
            _ => [Placement("size", "d · Диаметр")]
        };
        PositionFields = [Placement("x", "X · Начало"), Placement("y", "Y · Начало"),
            Placement("heading", IsChain ? "ψ · Направление" : "ψ · Поворот всей формы", "°")];
    }

    public void Undo() => Restore(undo, redo);
    public void Redo() => Restore(redo, undo);
    private void Restore(List<WorkspaceData> from, List<WorkspaceData> to)
    {
        if (from.Count == 0) return;
        var previous = state;
        to.Add(previous);
        state = from[^1];
        from.RemoveAt(from.Count - 1);
        if (state == previous with { Presentation = state.Presentation }) RefreshPresentation();
        else Refresh();
    }

    private void ChangePart(PartDraft part, bool rebuild = true)
    {
        if (part.Source is { Edited: false } source && !Equals(Part, part))
            part = part with { Source = source with { Edited = true } };
        Commit(state with { Part = part }, rebuild, false);
    }
    private void Record(WorkspaceData next)
    {
        undo.Add(state);
        if (undo.Count > 200) undo.RemoveAt(0);
        redo.Clear();
        state = next;
    }
    private void Commit(WorkspaceData next, bool rebuild, bool methodOnly)
    {
        if (next == state) return;
        Record(next);
        if (rebuild) Refresh();
        else
        {
            if (methodOnly) { EvaluateTool(); Changed(nameof(Evaluation)); Changed(nameof(MethodSource)); }
            else
            {
                EvaluatePart();
                Changed(nameof(Drawing)); Changed(nameof(DxfSummary)); Changed(nameof(CanExportDxf));
            }
            HeaderChanged();
        }
    }
    private void EvaluatePart()
    {
        Drawing = GeometryPresenter.Evaluate(engine, Part, Dimensions, Links);
        Drawing.SetFormat(DisplayUnits);
        Blank.Attach(state.Blank, Part, Drawing);
    }
    public bool BeginBatch()
    {
        if (Part.Id == null || !Drawing.IsValid || Blank.UseCorrection || Blank.Result?.BlankLengthMm is not > 0) return false;
        Batch.Start(BatchPattern.New(Part, state.Blank ?? BlankDraft.Empty));
        return true;
    }
    public bool SendBlankToCutting()
    {
        if (!Blank.CanTransfer || Blank.Result is not { BlankLengthMm: double length } result ||
            !Cutting.CanAddDemand || Cutting.IsExample) return false;
        string profile = Blank.SectionDescription;
        string designation = result.MassBasis == MassBasis.Unavailable ? "" : BatchCutCandidate.StockMaterial(result);
        string condition = result.MassBasis == MassBasis.Unavailable ? "" :
            (result.Density?.State ?? result.LinearWeight?.State ?? "").Trim();
        if (designation.Length > 256 || condition.Length > 256) return false;
        var used = Cutting.Demands.Select(x => x.Id.Trim()).ToHashSet(StringComparer.Ordinal);
        string code = Part.Id ?? "CHAIN";
        int order = 1;
        while (used.Contains(code + "-" + order)) ++order;
        var source = new BlankOrigin(result.Method.Id, result.Method.Version, FormVersion, result.Status,
            result.GeometricLengthMm!.Value, result.TechnicalCorrectionMm, result.AllowanceTotalMm!.Value, length);
        return Cutting.Import(new CutInput(code + "-" + order, designation, condition, profile, Raw(length), "1", true,
            Origin: source));
    }
    private void HeaderChanged()
    {
        Changed(nameof(CanUndo)); Changed(nameof(CanRedo)); Changed(nameof(Title)); Changed(nameof(IsDirty));
    }
    private void Refresh()
    {
        SynchronizeUnits();
        Spatial.Attach(state.Tube);
        Cutting.Attach(state.Cut);
        Batch.Attach(state.Batch);
        BuildEditors();
        BuildMethodEditors();
        EvaluatePart();
        EvaluateTool();
        Changed(string.Empty);
    }
}
