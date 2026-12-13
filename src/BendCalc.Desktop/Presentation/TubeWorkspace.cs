using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using BendCalc.Calculations;
using BendCalc.Infrastructure.Export;
using BendCalc.Spatial;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

/// <summary>Frame, path, dimensioned section and material evidence for a standalone 3D tube.</summary>
public sealed partial class TubeWorkspace : Observable
{
    private TubeDraft draft = TubeDraft.Empty;
    private readonly Action<TubeDraft> record;
    internal TubeWorkspace(Action<TubeDraft> save)
    {
        record = save;
        Rebind(); Evaluate();
    }

    public IReadOnlyList<Choice> Shapes { get; } = [new("round", "Круглая труба"), new("profile", "Профильная труба")];
    public IReadOnlyList<Choice> MassOptions { get; } =
        [new("none", "Без массы"), new("density", "Плотность и площадь"), new("linear", "Погонная масса")];
    public bool IsExample => draft.Example;
    public bool Profile => draft.Shape == "profile";
    public bool UseEnds
    {
        get => draft.UseEnds;
        set { if (value != draft.UseEnds) Edit(draft with { UseEnds = value }, true); }
    }
    public string Shape
    {
        get => draft.Shape;
        set
        {
            if (value != Shape && Shapes.Any(c => c.Key == value))
                Edit(draft with { Shape = value, Confirmed = null }, true);
        }
    }
    public string MassKey
    {
        get => draft.MassKey;
        set
        {
            if (value != MassKey && MassOptions.Any(c => c.Key == value))
                Edit(draft with { MassKey = value, Confirmed = null }, true);
        }
    }
    public IReadOnlyList<Field> Fields { get; private set; } = [];
    public IReadOnlyList<Field> FrameFields { get; private set; } = [];
    public IReadOnlyList<Field> SectionFields { get; private set; } = [];
    public IReadOnlyList<Field> EndFields { get; private set; } = [];
    public IReadOnlyList<Field> MaterialFields { get; private set; } = [];
    public IReadOnlyList<TubeRow> Rows { get; private set; } = [];
    public IReadOnlyList<TubeMapRow> Map { get; private set; } = [];
    public SpatialTubeResult? Geometry { get; private set; }
    public BlankResult? Stock { get; private set; }
    public CurveScene? Scene { get; private set; }
    public IReadOnlyList<Notice> Notices { get; private set; } = [];
    public bool CanAdd => Rows.Count < TubeDraft.MaxLinks;
    public bool Valid => Geometry is { IsValid: true };
    public bool Invalid => !Valid;
    public bool NeedConfirmation => MassKey != "none" && draft.Confirmed != Fingerprint();
    public string OrientationText => Profile
        ? $"γ = {draft.Inputs["orientation"]}° от нормали начальной плоскости вокруг касательной. " +
            "Угол хранится для карты; проверка габарита — по описанному цилиндру, без скручивания."
        : "Для круглого сечения поворот вокруг касательной не меняет габарит.";
    public string Origin => IsExample ? "Демонстрационный пример" : "Собственные данные";
    public string Clearance => Geometry?.Clearance switch
    {
        SpatialClearance.ProvenClear => "По консервативной проверке несоседние габариты разделены",
        SpatialClearance.Indeterminate => "Просвет не подтверждён. Это не доказательство столкновения",
        _ => "Просвет не проверен"
    };
    public string Status => $"{Origin} · {(Valid ? "геометрическая оценка" : "нет расчёта оси")}. {Clearance}.";
    public string Axis => Show(Geometry?.TotalLengthMm);
    public string WithEnds => Show(Stock?.BlankLengthMm);
    public string EndTotal => Show(Stock?.AllowanceTotalMm);
    public string ProductMass => Show(Stock?.ProductMassKg, "кг");
    public string BlankMass => Show(Stock?.BlankMassKg, "кг");
    public string Area => Show(Stock?.SectionAreaMm2, "мм²");
    public string SectionNote => Profile
        ? $"{draft.Inputs["profile"]} · {draft.Inputs["width"]} × {draft.Inputs["height"]} мм · γ = {draft.Inputs["orientation"]}°"
        : $"Ø{draft.Inputs["diameter"]} × {draft.Inputs["wall"]} мм";
    public string Equation => Stock?.BlankLengthMm is double length
        ? $"L = {Raw(Geometry!.TotalLengthMm!.Value)} мм + ({Raw(Stock.AllowanceTotalMm!.Value)} мм) = {Raw(length)} мм"
        : "Нет расчёта длины с припусками.";
    public string EndPoint => !Valid ? "" : $"Конец по XYZ: {Map[^1].To} мм";
    public string IssueTitle => $"Диагностика ({Notices.Count})";
    public const string Scope = "Расчётная карта, не управляющая программа. Технологическая поправка и проверка оснастки не выполнялись.";
    private OutputFormat output = OutputFormat.Default;
    internal void SetFormat(OutputFormat value)
    {
        if (value == output) return;
        output = value;
        Changed(nameof(Axis)); Changed(nameof(WithEnds)); Changed(nameof(EndTotal));
        Changed(nameof(ProductMass)); Changed(nameof(BlankMass)); Changed(nameof(Area));
    }
    private string Show(double? value, string unit = "мм") => output.Show(value, unit);

    public void Clear() => Edit(TubeDraft.Empty, true);
    public void Example() => Edit(TubeDraft.Demo, true);
    public void Remember(ReportIdentity identity)
    {
        Workspace.ValidateIdentity(identity);
        if (identity != draft.Identity) Edit(draft with { Identity = identity });
    }
    public void Add(bool arc, TubeRow? after = null)
    {
        if (!CanAdd) return;
        int index = after == null ? Rows.Count : Index(after) + 1;
        if (after != null && index == 0) return;
        Insert(index, new(FreeId(arc), arc, "", "", ""));
    }
    public void Duplicate(TubeRow row)
    {
        int i = Index(row);
        if (CanAdd && i >= 0) Insert(i + 1, draft.Links[i] with { Id = FreeId(row.IsArc) });
    }
    public void Remove(TubeRow row)
    {
        int i = Index(row);
        if (i >= 0) Edit(draft with { Links = draft.Links.RemoveAt(i) }, true);
    }
    public void Move(TubeRow row, int shift)
    {
        int i = Index(row), target = i + shift;
        if (i < 0 || target < 0 || target >= Rows.Count || target == i) return;
        Edit(draft with { Links = draft.Links.RemoveAt(i).Insert(target, draft.Links[i]) }, true);
    }

    private string FreeId(bool arc)
    {
        string prefix = arc ? "A" : "S";
        var existing = Rows.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        int n = 1;
        while (existing.Contains(prefix + n)) n++;
        return prefix + n;
    }
    private void Insert(int index, TubeEntry entry) => Edit(draft with { Links = draft.Links.Insert(index, entry) }, true);
    private int Index(TubeRow row)
    {
        for (int i = 0; i < Rows.Count; i++) if (ReferenceEquals(row, Rows[i])) return i;
        return -1;
    }

    private void Edit(TubeDraft next, bool rebuild = false)
    {
        if (draft == next) return;
        draft = next;
        record(draft);
        if (rebuild) Rebind();
        Evaluate();
        Changed(string.Empty);
    }
    internal void Attach(TubeDraft? next)
    {
        next ??= TubeDraft.Empty;
        if (ReferenceEquals(next, draft)) return;
        draft = next;
        Rebind(); Evaluate();
        Changed(string.Empty);
    }

    private void Rebind()
    {
        Fields = TubeDraft.Specs.Select(f =>
        {
            var key = f.Key;
            string current = draft.Inputs[key];
            return new Field(key, f.Label, f.Unit, () => current, value =>
            {
                if (draft.Inputs[key] != current) return;
                current = value;
                bool changed = SectionFields.Concat(MaterialFields).Any(field => field.Key == key);
                Edit(draft with { Inputs = draft.Inputs.SetItem(key, value), Confirmed = changed ? null : draft.Confirmed });
            }, limit: f.Limit);
        }).ToArray();
        FrameFields = Fields.Take(9).ToArray();
        SectionFields = Profile ? Fields.Skip(11).Take(4).ToArray() : Fields.Skip(9).Take(2).ToArray();
        EndFields = UseEnds ? Fields.Skip(15).Take(4).ToArray() : [];
        MaterialFields = MassKey == "none" ? [] : Fields.Skip(19).Where(f => f.Key switch
        {
            "linear" => MassKey == "linear",
            "density" => MassKey == "density",
            "area" or "areaSource" or "areaVersion" => Profile && MassKey == "density",
            _ => true
        }).ToArray();
        Rows = draft.Links.Select((original, i) =>
        {
            var row = original;
            return new TubeRow(original, entry =>
            {
                if (i >= draft.Links.Length || row != draft.Links[i]) return;
                row = entry;
                Edit(draft with { Links = draft.Links.SetItem(i, entry) });
            });
        }).ToArray();
    }

    private string Fingerprint()
    {
        var values = SectionFields.Concat(MaterialFields).Select(f => new { f.Key, f.Text }).ToArray();
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Shape, MassKey, IsExample, values })));
    }
    public void ConfirmMaterial()
    {
        if (NeedConfirmation && Valid && ValidMassInput(null))
            Edit(draft with { Confirmed = Fingerprint() });
    }

    private bool ValidMassInput(List<Notice>? diagnostics)
    {
        bool usable = true;
        foreach (var f in MaterialFields.Where(f => f.Key != "comment"))
        {
            if (f.Unit == "" ? !string.IsNullOrWhiteSpace(f.Text) : Parse(f.Text) is > 0) continue;
            diagnostics?.Add(new("BC-001", f.Label, "Нет корректного значения свойства.",
                "Укажите положительное число с единицами или заполните источник записи."));
            usable = false;
        }
        if (Profile && MassKey == "density" && Parse(draft.Inputs["area"]) is double area &&
            Parse(draft.Inputs["width"]) is double width && Parse(draft.Inputs["height"]) is double height &&
            area >= width * height)
        {
            diagnostics?.Add(new("BC-012", "Площадь профиля", "Площадь полой трубы не меньше габаритного прямоугольника.",
                "Проверьте размеры или введите документированную погонную массу вместо приближённой площади."));
            usable = false;
        }
        return usable;
    }
    public bool CanConfirm => NeedConfirmation && Valid && ValidMassInput(null);
}
