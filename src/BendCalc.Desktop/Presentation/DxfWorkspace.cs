using System.Collections.Immutable;
using System.IO;
using BendCalc.Dxf;
using BendCalc.Geometry;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public sealed class DxfObjectRow : Observable
{
    private readonly Action modified;
    public DxfEntity Entity { get; }
    public string Plane => Entity.PlaneZ is double z ? Display(z) : "—";
    public string Note => Entity.Issue ?? (Entity.DeclaredClosed ? "Замкнут" : "Поддерживается") +
        (Entity.Reflected ? " · нормаль −Z" : "");
    public bool InSelection { get; private set; }
    public bool CanAdd => !InSelection && Entity.ModelSpace;
    private bool omit;
    public bool Omitted
    {
        get => omit;
        set
        {
            if (!InSelection || omit == value) return;
            omit = value;
            Changed();
            modified();
        }
    }

    internal DxfObjectRow(DxfEntity entity, Action changed) { Entity = entity; modified = changed; }
    public void Add()
    {
        if (!CanAdd) return;
        Member(true);
        modified();
    }
    internal void Member(bool add)
    {
        InSelection = add;
        omit = false;
        Changed(string.Empty);
    }
}

public sealed record DxfTraceRow(int Number, DxfTrace Source)
{
    private static string Pair(Point2 p) => $"({Display(p.X, 7)}; {Display(p.Y, 7)})";
    public string From => Pair(Source.StartMm);
    public string To => Pair(Source.EndMm);
    public string Geometry => Source.CenterMm is Point2 c
        ? $"R {Display(Source.RadiusMm!.Value, 7)} · C {Pair(c)} · {Display(double.RadiansToDegrees(Source.SweepRadians), 7)}°"
        : "Прямая";
    public string Direction => (Source.Reversed ? "Обратно" : "Прямо") +
        $" · {Display(double.RadiansToDegrees(Source.StartHeadingRadians), 5)}°";
}

internal sealed record DxfImport(DxfOrigin Origin, GeometryModel Model, string Path);

/// <summary>Two-phase exchange. Selection, interpretation and exclusions are invalidated together.</summary>
public sealed class DxfWorkspace : Observable
{
    private DxfDocument? document;
    private string? path;
    private string unitKey = "", pathKey = "";
    private bool reverse;
    private DxfSelection? awaitingConfirmation;
    private readonly Section? section;
    internal PartDraft Original { get; }
    public string SectionText { get; }
    public bool HasSection => section != null;
    public bool HasDocument => document is not null;
    public bool CanChooseUnit => document is { Units: null, UnsupportedScale: false, IsReadable: true };
    public string Heading => document == null ? "Откройте ASCII DXF размером до 8 МиБ." :
        $"{Path.GetFileName(path)} · модель: {ModelRows.Count} · листы: {PaperRows.Count} · " +
        $"$INSUNITS: {document.InsUnits?.ToString() ?? "не задан"}" + (document.UnsupportedScale ? " (не поддерживается)" : "");
    public string Digest => document?.SourceSha256 ?? "";
    public string SelectionText => $"Выбрано: {SelectedCount} · исключено: {OmittedCount}" +
        (OmittedCount > 0 ? " · только частичный расчёт" : "");
    public int SelectedCount { get; private set; }
    public int OmittedCount { get; private set; }
    public bool CanConfirm => awaitingConfirmation != null;
    public string PreviewText { get; private set; } = "";
    public string ConfirmationText => PreviewText + "\n" + SectionText + "\n" + SelectionText +
        (OmittedCount == 0 ? "" : "\nИсключить: " + string.Join(", ", ModelRows.Where(r => r.Omitted).Take(16)
            .Select(r => r.Entity.Id)) + (OmittedCount > 16 ? "… (полный список в диагностике)" : "")) +
        "\n\nПодтверждаете назначение и направление цепочки? Текущая деталь, её припуски и реквизиты будут заменены. " +
        "Исполнения и раскрой останутся независимыми снимками. Доступна отмена (Ctrl+Z).";

    public IReadOnlyList<DxfObjectRow> ModelRows { get; private set; } = [];
    public IReadOnlyList<DxfObjectRow> PaperRows { get; private set; } = [];
    public IReadOnlyList<string> Layers { get; private set; } = [];
    public IReadOnlyList<Notice> Notices { get; private set; } = [];
    public IReadOnlyList<DxfTraceRow> TraceRows { get; private set; } = [];
    public IReadOnlyList<Choice> Units { get; } = [new("", "Укажите единицы"),
        .. Enum.GetValues<DxfUnit>().Select(u => new Choice(u.ToString(), UnitLabel(u)))];
    public IReadOnlyList<Choice> Kinds { get; } = [new("", "Укажите назначение"),
        .. Enum.GetValues<DxfPathKind>().Select(k => new Choice(k.ToString(), KindLabel(k)))];

    internal static string UnitLabel(DxfUnit unit) => unit switch
    {
        DxfUnit.Millimeters => "мм", DxfUnit.Centimeters => "см", DxfUnit.Meters => "м",
        DxfUnit.Inches => "дюймы", DxfUnit.Feet => "футы", _ => "Не задано"
    };
    internal static string KindLabel(DxfPathKind kind) => kind switch
    {
        DxfPathKind.Axis => "Ось", DxfPathKind.LeftBoundary => "Левая граница по обходу",
        DxfPathKind.RightBoundary => "Правая граница по обходу", _ => "Не задано"
    };
    public string UnitKey
    {
        get => unitKey;
        set { if (CanChooseUnit && Units.Any(c => c.Key == value) && unitKey != value) { unitKey = value; Invalidate(); } }
    }
    public string PathKey
    {
        get => pathKey;
        set { if (Kinds.Any(c => c.Key == value) && pathKey != value) { pathKey = value; Invalidate(); } }
    }
    public bool Reverse
    {
        get => reverse;
        set { if (reverse != value) { reverse = value; Invalidate(); } }
    }

    internal DxfWorkspace(PartDraft part, Section? input, string description)
    {
        Original = part;
        section = input;
        SectionText = input is null ? "Сначала задайте сечение в окне «Геометрия»." : description;
    }

    private static Notice Note(DxfDiagnostic d) => new(d.Code,
        d.Target + (d.Line == null ? "" : $" · строка {d.Line}"), d.Message, d.Hint);
    private void Invalidate()
    {
        awaitingConfirmation = null;
        SelectedCount = ModelRows.Count(r => r.InSelection);
        OmittedCount = ModelRows.Count(r => r.Omitted);
        TraceRows = [];
        PreviewText = "";
        Notices = document?.Diagnostics.Select(Note).ToArray() ?? [];
        Changed(string.Empty);
    }

    private void Reset()
    {
        document = null;
        path = null;
        reverse = false;
        unitKey = pathKey = "";
        ModelRows = [];
        PaperRows = [];
        Layers = [];
        Invalidate();
    }

    public void Open(string file)
    {
        Reset();
        if (!DxfOrigin.SafeName(Path.GetFileName(file))) throw new InvalidDataException("Недопустимое имя DXF.");
        var inspected = DxfExchange.Inspect(DxfFiles.Read(file));
        path = Path.GetFullPath(file);
        document = inspected;
        unitKey = inspected.Units?.ToString() ?? "";
        ModelRows = inspected.Entities.Where(e => e.ModelSpace).Select(e => new DxfObjectRow(e, Invalidate)).ToArray();
        PaperRows = inspected.Entities.Where(e => !e.ModelSpace).Select(e => new DxfObjectRow(e, Invalidate)).ToArray();
        Layers = ModelRows.Select(x => x.Entity.Layer).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Invalidate();
    }

    public void AddLayer(string layer)
    {
        if (document == null) return;
        HashSet<string> add = new(document.ModelIds(layer), StringComparer.Ordinal);
        foreach (var row in ModelRows)
            if (!row.InSelection && add.Contains(row.Entity.Id)) row.Member(true);
        Invalidate();
    }
    public void ClearSelection()
    {
        foreach (var row in ModelRows.Where(r => r.InSelection)) row.Member(false);
        Invalidate();
    }

    public bool Preview()
    {
        Invalidate();
        if (document == null || !document.IsReadable) return false;
        if (!Enum.TryParse<DxfPathKind>(PathKey, out var kind))
            return Reject(new("BC-015", "Назначение", "Укажите ось или сторону относительно направления обхода.",
                "Проверьте направление в таблице и на эскизе."));
        if (section == null)
            return Reject(new("BC-001", "Сечение", "Для определения оси нужно сечение.", SectionText));
        var selection = new DxfSelection(ModelRows.Where(r => r.InSelection).Select(r => r.Entity.Id).ToArray(),
            section, kind, false, Enum.TryParse<DxfUnit>(UnitKey, out var units) ? units : null,
            ModelRows.Where(r => r.Omitted).Select(r => r.Entity.Id).ToArray(), Reverse);
        var result = DxfExchange.Import(document, selection);
        Notices = result.Diagnostics.Where(d => d.Target != "confirmation").Select(Note).ToArray();
        if (result.Trace.Count > 0 && result.Units != null && result.PlaneZmm != null &&
            result.Diagnostics.All(d => !d.IsError || d.Target == "confirmation"))
        {
            TraceRows = result.Trace.Select((s, i) => new DxfTraceRow(i + 1, s)).ToArray();
            awaitingConfirmation = selection;
            PreviewText = $"{KindLabel(kind)} · {UnitLabel(result.Units.Value)} → мм · XY, Z = {Raw(result.PlaneZmm.Value)} мм · " +
                $"{(result.Closed == true ? "замкнута" : "открыта")} · {(Reverse ? "обратный" : "исходный")} обход. " +
                $"Начало {TraceRows[0].From} → конец {TraceRows[^1].To} мм.";
        }
        Changed(string.Empty);
        return CanConfirm;
    }

    internal bool Reject(Notice reason)
    {
        awaitingConfirmation = null;
        PreviewText = "";
        TraceRows = [];
        Notices = [reason];
        Changed(string.Empty);
        return false;
    }

    internal DxfImport? Confirm()
    {
        var selection = awaitingConfirmation;
        if (selection == null || document == null || path == null) return null;
        awaitingConfirmation = null;
        if (DxfFiles.Compare(path, document.SourceSha256) != DxfVerification.Matched)
        {
            Reset();
            Reject(new("BC-015", "Источник", "Файл изменён либо недоступен. Импорт отменён.",
                "Выберите исходный файл заново и проверьте выбор объектов."));
            return null;
        }
        var result = DxfExchange.Import(document, selection with { Confirmed = true });
        Notices = result.Diagnostics.Select(Note).ToArray();
        Changed(string.Empty);
        if (!result.IsValid || result.Model == null) return null;
        var omitted = selection.ConfirmedOmissions!.ToImmutableArray();
        var source = new DxfOrigin(Path.GetFileName(path), document.SourceSha256, result.Units!.Value,
            document.Units == null, selection.Kind, selection.Reverse, result.PlaneZmm!.Value,
            selection.EntityIds.Except(omitted).ToImmutableArray(), omitted);
        source.Validate();
        return new(source, result.Model, path);
    }
}
