using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BendCalc.Calculations;
using BendCalc.Geometry;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public sealed class BlankWorkspace : Observable
{
    private BlankDraft draft = BlankDraft.Empty;
    private readonly Action<BlankDraft>? record;
    private Drawing? drawing;
    private PartDraft? part;
    private MassSection? activeSection;
    private string? scope;
    internal BlankWorkspace(Action<BlankDraft> changed)
    {
        record = changed;
        Rebind();
    }

    private BlankWorkspace(BlankDraft data, PartDraft shape, Drawing scene)
    {
        draft = data;
        drawing = scene;
        part = shape;
        Evaluate();
    }
    internal static (BlankResult? Result, IReadOnlyList<Notice> Diagnostics, string Section) EvaluateBatch(
        BlankDraft input, PartDraft shape, Drawing scene)
    {
        var evaluation = new BlankWorkspace(input, shape, scene);
        return (evaluation.Result, evaluation.Notices, evaluation.SectionDescription);
    }

    public BlankResult? Result { get; private set; }
    public MethodCard Method => BlankCalculator.Method;
    public IReadOnlyList<Notice> Notices { get; private set; } = [];
    public IReadOnlyList<Field> MaterialFields { get; private set; } = [];
    public IReadOnlyList<Field> CorrectionFields { get; private set; } = [];
    public IReadOnlyList<AllowanceRow> Allowances { get; private set; } = [];
    public IReadOnlyList<Choice> Materials { get; private set; } = [];
    public bool CanAdd => Allowances.Count < BlankCalculator.MaximumAllowances;
    public bool CanTransfer => Result is { BlankLengthMm: > 0, Status: CalculationStatus.Geometric or CalculationStatus.Profiled }
        && CutParser.Exact(Raw(Result.BlankLengthMm.Value)) != null;
    public string MaterialKey
    {
        get => draft.Material;
        set
        {
            if (value == null || value == MaterialKey || !Materials.Any(x => x.Key == value)) return;
            var published = DensityCatalog.All.FirstOrDefault(d => d.Id == value);
            Edit(draft with { Material = value, Published = published }, true);
        }
    }
    public bool IsCustom => MaterialKey is "density" or "linear";
    public bool IsPublished => draft.Published != null;
    public bool IsLinear => MaterialKey == "linear";
    public bool IsRound => part?.Section == SectionKind.Round;
    public bool ShowTubeOption => IsRound || IsTube;
    public bool IsTube
    {
        get => draft.Tube;
        set { if (value != IsTube) Edit(draft with { Tube = value }, true); }
    }
    public string Wall
    {
        get => draft.Wall;
        set { if (value != null && value != Wall) Edit(draft with { Wall = value }); }
    }
    public bool UseCorrection
    {
        get => draft.UseCorrection;
        set { if (value != UseCorrection) Edit(draft with { UseCorrection = value, ConfirmedScope = null }, true); }
    }
    public bool NeedApproval => UseCorrection && scope != null && draft.ConfirmedScope != scope;
    public bool NeedLinear => IsLinear && activeSection != null && draft.LinearSection != activeSection;
    public string MaterialNote => draft.Published is { } seed
        ? $"Опубликовано · {seed.Id} / {seed.Version} · {seed.State}\n{Raw(seed.DensityKgPerM3)} кг/м³ · {seed.Comment}\n{seed.Source}"
        : IsCustom ? "Собственная запись. Статус нормативной или опубликованной не присваивается."
        : "При отсутствии плотности или погонной массы остаётся расчёт длины.";
    public string SectionDescription => activeSection?.Kind switch
    {
        MassSectionKind.Round => $"Круг Ø{Raw(activeSection.SizeMm!.Value)}",
        MassSectionKind.RoundTube => $"Труба Ø{Raw(activeSection.SizeMm!.Value)} × {Raw(activeSection.WallMm!.Value)}",
        MassSectionKind.Rectangle => $"Прямоугольник {Raw(activeSection.SizeMm!.Value)} × {Raw(activeSection.HeightMm!.Value)}",
        MassSectionKind.Hexagon => $"Шестигранник S{Raw(activeSection.SizeMm!.Value)}",
        _ => "Сечение не определено"
    };
    public string Status => Result?.Status switch
    {
        CalculationStatus.Geometric => "Геометрическая оценка заготовки",
        CalculationStatus.Profiled => "По поправке пользователя",
        CalculationStatus.Partial => "Частичная длина не даёт заготовки",
        _ => "Расчёт заготовки недействителен"
    };
    private OutputFormat display = OutputFormat.Default;
    internal void SetFormat(OutputFormat value)
    {
        if (value == display) return;
        display = value;
        Changed(nameof(Length)); Changed(nameof(Axis)); Changed(nameof(Total)); Changed(nameof(Delta));
        Changed(nameof(Area)); Changed(nameof(ProductMass)); Changed(nameof(BlankMass)); Changed(nameof(Substitution));
    }
    public string Length => display.Show(Result?.BlankLengthMm);
    public string RawLength => Result?.BlankLengthMm is double x ? Raw(x) + " мм" : "—";
    public string Axis => display.Show(drawing?.Model?.Length);
    public string Total => display.Show(Result?.AllowanceTotalMm);
    public string Delta => UseCorrection ? display.Show(Result?.TechnicalCorrectionMm) : "Не учтена";
    public string Area => display.Show(Result?.SectionAreaMm2, "мм²");
    public string ProductMass => display.Show(Result?.ProductMassKg, "кг");
    public string BlankMass => display.Show(Result?.BlankMassKg, "кг");
    public string MassSource => Result?.MassBasis switch
    {
        MassBasis.DensityAndArea => "Площадь сечения и плотность",
        MassBasis.LinearWeight => "Подтверждённая погонная масса",
        _ => "Масса недоступна"
    };
    public string Substitution => Result is not { BlankLengthMm: double, GeometricLengthMm: double axis,
        AllowanceTotalMm: double total } ? "" :
        $"Lзаг = {Raw(axis)} мм" + (Result.TechnicalCorrectionMm is double delta ? $" + ({Raw(delta)} мм)" : "") +
        $" + ({Raw(total)} мм) = {RawLength}";

    public void CopyPublished()
    {
        if (draft.Published is not { } seed) return;
        var fields = draft.Custom.SetItem("id", seed.Id + ".user").SetItem("name", seed.Designation)
            .SetItem("state", seed.State).SetItem("value", Raw(seed.DensityKgPerM3))
            .SetItem("source", seed.Source).SetItem("version", "1").SetItem("comment", seed.Comment);
        Edit(draft with { Material = "density", Custom = fields, Published = null }, true);
    }
    public void ConfirmLinearSection()
    {
        if (NeedLinear) Edit(draft with { LinearSection = activeSection }, true);
    }
    public void ConfirmCorrection()
    {
        if (NeedApproval) Edit(draft with { ConfirmedScope = scope }, true);
    }
    public void AddAllowance()
    {
        if (CanAdd) Edit(draft with { Rows = draft.Rows.Add(new()) }, true);
    }
    public void RemoveAllowance(int index)
    {
        if (index >= 0 && index < Allowances.Count) Edit(draft with { Rows = draft.Rows.RemoveAt(index) }, true);
    }
    public void Reset() => Edit(BlankDraft.Empty, true);

    internal void Attach(BlankDraft? saved, PartDraft shape, Drawing scene)
    {
        var next = saved ?? BlankDraft.Empty;
        bool rebind = !ReferenceEquals(next, draft);
        draft = next;
        drawing = scene;
        part = shape;
        if (rebind) Rebind();
        Evaluate();
        Changed(string.Empty);
    }

    private void Edit(BlankDraft next, bool structure = false)
    {
        if (draft == next) return;
        draft = next;
        if (structure) Rebind();
        record?.Invoke(draft);
        Evaluate();
        Changed(string.Empty);
    }

    private void Rebind()
    {
        List<Choice> materials = [new("none", "Массу не считать"), new("density", "Своя плотность"),
            new("linear", "Своя погонная масса")];
        materials.AddRange(DensityCatalog.All.Select(d => new Choice(d.Id, $"{d.Designation} · {Raw(d.DensityKgPerM3)} кг/м³")));
        if (draft.Published is { } old && materials.All(x => x.Key != old.Id))
            materials.Add(new(old.Id, old.Designation + " · сохранённый снимок"));
        Materials = materials;
        Allowances = draft.Rows.Select((row, i) => new AllowanceRow(row, edited =>
        {
            if (i >= draft.Rows.Length || !ReferenceEquals(row, draft.Rows[i])) return;
            row = edited;
            Edit(draft with { Rows = draft.Rows.SetItem(i, row) });
        })).ToArray();
        Field Material(string key, string label, string unit = "")
        {
            string stored = IsLinear && key == "value" ? "linear" : key;
            string text = draft.Custom[stored];
            return new Field(key, label, unit, () => text, v =>
            {
                text = v;
                Edit(draft with { Custom = draft.Custom.SetItem(stored, v) });
            }, limit: key == "value" ? 64 : 500);
        }
        MaterialFields = !IsCustom ? [] :
        [
            Material("id", "ID материала"), Material("name", "Обозначение"), Material("state", "Состояние"),
            Material("value", IsLinear ? "Погонная масса" : "Плотность", IsLinear ? "кг/м" : "кг/м³"),
            Material("source", "Источник и место в документе"), Material("version", "Редакция"), Material("comment", "Комментарий")
        ];
        Field Correction(string key, string label, string unit = "")
        {
            string text = draft.Correction[key];
            return new Field(key, label, unit, () => text, v =>
            {
                text = v;
                Edit(draft with { Correction = draft.Correction.SetItem(key, v), ConfirmedScope = null });
            }, limit: key == "delta" ? 64 : 500);
        }
        CorrectionFields = !UseCorrection ? [] :
        [
            Correction("delta", "Δ · Поправка со знаком", "мм"), Correction("basis", "Основание"),
            Correction("operation", "Технологическая операция"), Correction("code", "ID эффекта / профиля"),
            Correction("version", "Версия"), Correction("source", "Источник"),
            Correction("author", "Автор"), Correction("date", "Дата · дд.мм.гггг")
        ];
    }

    private string ScopeId(PartDraft shape)
    {
        var ordered = StringComparer.Ordinal;
        var data = new
        {
            shape.Id, shape.Version, shape.Basis, shape.Variant, shape.Section, shape.Mirror, shape.Reverse, shape.Closed,
            parameters = shape.Parameters.OrderBy(x => x.Key, ordered), placement = shape.Placement.OrderBy(x => x.Key, ordered),
            shape.Links, draft.Material, draft.Published, draft.Tube, draft.Wall,
            custom = draft.Custom.OrderBy(x => x.Key, ordered), correction = draft.Correction.OrderBy(x => x.Key, ordered)
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
    }

    private void Evaluate()
    {
        Result = null;
        scope = null;
        activeSection = null;
        Notices = [];
        if (drawing?.Model is not { } model || part is null)
        {
            Notices = drawing?.Diagnostics ?? [];
            return;
        }
        if (IsTube && !IsRound)
        {
            Notices = [new("BC-004", "Сечение", "Круглая труба несовместима с выбранным сечением.",
                "Выберите круг с наружным диаметром или отключите режим трубы.")];
            return;
        }
        double size = Parse(part.Placement["size"])!.Value;
        activeSection = part.Section switch
        {
            SectionKind.Rectangle => MassSection.Rectangle(size, Parse(part.Placement["height"])!.Value),
            SectionKind.Hexagon => MassSection.Hexagon(size),
            _ => IsTube ? MassSection.Tube(size, Parse(Wall) ?? double.NaN) : MassSection.Round(size)
        };
        if (IsTube && Parse(Wall) == null)
        {
            activeSection = null;
            Notices = [new(Wall.Length == 0 ? "BC-001" : "BC-002", "Стенка", "Не задана корректная толщина стенки.",
                "Введите толщину стенки круглой трубы в мм.")];
            return;
        }
        var c = draft.Custom;
        var rows = draft.Rows.Select(x => new BlankAllowance(x.Id, x.Purpose, Parse(x.Length) ?? double.NaN,
            x.Basis, x.Operation)).ToImmutableArray();
        DensityRecord? density = draft.Published;
        LinearWeightRecord? linear = null;
        if (MaterialKey == "density")
            density = new(c["id"], c["name"], c["state"], Parse(c["value"]) ?? double.NaN,
                c["source"], c["version"], c["comment"], MaterialDataKind.User);
        if (IsLinear && draft.LinearSection is not null)
            linear = new(c["id"], c["name"], c["state"], draft.LinearSection, Parse(c["linear"]) ?? double.NaN,
                c["source"], c["version"], c["comment"], MaterialDataKind.User);
        BlankCorrection? correction = null;
        if (UseCorrection)
        {
            scope = ScopeId(part);
            if (NeedApproval)
            {
                Notices = [new("BC-012", "Поправка", "Для текущих условий применение поправки не подтверждено.",
                    "Сверьте геометрию, материал и источник. Подтвердите применение либо отключите поправку.")];
                return;
            }
            var x = draft.Correction;
            DateOnly.TryParseExact(x["date"], "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date);
            var profile = new ProfileReference(x["code"], x["version"], x["source"], x["author"], date, ProfileStatus.User);
            correction = new(Parse(x["delta"]) ?? double.NaN, x["basis"], x["operation"], profile);
        }
        Result = BlankCalculator.Calculate(new(model.Length, activeSection, rows, density, linear, correction,
            model.IsPartial ? model.IncludedLength : null));
        var notices = Result.Diagnostics.Select(x => new Notice(x.Code,
            (x.Severity == DiagnosticSeverity.Error ? "Ошибка" : "Предупреждение") + " · " + x.Parameter, x.Reason, x.Correction)).ToList();
        if (NeedLinear) notices.Add(new("BC-012", "Погонная масса", "Сечение не подтверждено для записи.",
            "Проверьте размеры и применимость записи, затем подтвердите сечение."));
        if (Result.BlankLengthMm is double && !CanTransfer)
            notices.Add(new("CUT_PRECISION", "Длина", "Невозможен точный перенос в десятичный формат раскроя.",
                "Для заказа отдельно укажите подтверждённый производственный размер."));
        Notices = notices;
    }
}
