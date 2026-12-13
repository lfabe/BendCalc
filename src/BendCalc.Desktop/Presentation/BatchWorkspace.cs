using System.Collections.Immutable;
using System.Globalization;
using BendCalc.Application;
using BendCalc.Geometry;

namespace BendCalc.Desktop.Presentation;

public sealed partial class BatchWorkspace : Observable
{
    public const int MaximumRows = 2000;
    private BatchDraft draft = BatchDraft.Empty;
    private readonly Action<BatchDraft> record;
    private object commonSession = new();
    internal event Action? Recalculated;
    private BatchRow? selected;
    private string query = "", filter = "all";
    private IReadOnlyDictionary<string, string> units = ImmutableDictionary<string, string>.Empty;
    internal OutputFormat Units { get; private set; } = OutputFormat.Default;
    internal void SetFormat(OutputFormat value)
    {
        if (value == Units) return;
        Units = value;
        foreach (var row in Rows) row.UpdateFormat();
    }
    internal BatchPattern Pattern => draft.Template;
    internal IGeometryBuilder Geometry { get; }
    internal ExpressionEngine Expressions { get; } = new();
    internal IReadOnlyList<ExpressionField> CommonExpressions { get; private set; } = [];
    public IReadOnlyList<BatchColumn> Columns { get; private set; } = [];
    public IReadOnlyList<Field> Common { get; private set; } = [];
    public IReadOnlyList<BatchRow> Rows { get; private set; } = [];
    public IReadOnlyList<BatchRow> Visible { get; private set; } = [];
    public IReadOnlyList<BatchView> Views => draft.Views;
    public IReadOnlyList<string> Patterns => draft.Patterns.Select(p => p.Name).ToArray();
    public IReadOnlyList<Choice> Filters { get; } =
        [new("all", "Любой статус"), new("valid", "Без блокировок"), new("invalid", "Ошибки"), new("warnings", "С предупреждением")];
    public IReadOnlyList<Choice> Targets { get; private set; } = [];
    public string Summary => $"{Rows.Count} исполнений · действительных {Rows.Count(r => r.IsValid)} · видимых {Visible.Count}";
    public string Heading
    {
        get
        {
            var shape = Pattern.Shape;
            var t = TemplateCatalog.All.Single(f => f.Id == shape.Id);
            var scheme = t.Layouts.Single(l => l.Basis == shape.Basis && l.Variant == shape.Variant);
            return $"{t.Name} · {t.Id}/{t.Version} · {new LayoutChoice(scheme).Name}";
        }
    }
    public string Context => $"Материал: {MaterialName()}. Припуски: {Pattern.Blank.Rows.Length}. " +
        "Снимок не меняется при правке одиночной формы. Пустая ячейка размера наследует общее значение.";
    public bool CanAdd => Rows.Count < MaximumRows;
    public bool HasRows => Rows.Count > 0;
    public bool HasSelection => selected != null;
    public bool CanDuplicate => HasSelection && CanAdd;
    public int CheckedVisible => Visible.Count(x => x.Checked);
    public int HiddenChecked => Rows.Count(x => x.Checked) - CheckedVisible;
    public string Scope => $"Отмечено: {CheckedVisible} видно, {HiddenChecked} скрыто";
    public string Query => query;
    public string FilterKey => filter;
    public BatchRow? Selected
    {
        get => selected;
        set
        {
            if (ReferenceEquals(selected, value) || (value != null && !Visible.Contains(value))) return;
            if (value == null && Visible.Count != 0) return;
            selected = value;
            Changed(); Changed(nameof(HasSelection)); Changed(nameof(CanDuplicate));
        }
    }
    internal BatchWorkspace(IGeometryBuilder builder, Action<BatchDraft> changed)
    {
        Geometry = builder;
        record = changed;
        Rebuild();
    }

    internal string Unit(string key) => units.GetValueOrDefault(key) ?? "";
    internal bool IsTarget(string key) => Targets.Any(x => x.Key == key);
    private string MaterialName() => Pattern.Blank.Published?.Designation ??
        (Pattern.Blank.Material == "none" ? "не указан" : Pattern.Blank.Custom["name"]);

    internal void Attach(BatchDraft? data, bool newDocument = false)
    {
        var next = data ?? BatchDraft.Empty;
        if (newDocument)
        {
            Rows = [];
            selected = null;
        }
        else if (ReferenceEquals(draft, next)) return;
        draft = next;
        query = ""; filter = "all";
        Rebuild();
    }
    internal void Start(BatchPattern source)
    {
        var line = BatchInput.New();
        Replace(draft with { Template = source, Rows = [line] }, line.Uid, true);
    }
    public void Add()
    {
        var row = BatchInput.New();
        AddRows([row]);
    }
    public void Duplicate()
    {
        if (selected == null || !CanAdd) return;
        var row = selected.Item with { Uid = Guid.NewGuid() };
        Replace(draft with { Rows = draft.Rows.Insert(selected.Position + 1, row) }, row.Uid);
    }
    public void DeleteSelected()
    {
        if (selected != null) Replace(draft with { Rows = draft.Rows.RemoveAt(selected.Position) });
    }

    private void AddRows(IReadOnlyCollection<BatchInput> rows)
    {
        if (rows.Count == 0 || rows.Count + Rows.Count > MaximumRows)
            throw new InvalidOperationException($"Требуется от 1 до {MaximumRows} строк в ведомости.");
        Replace(draft with { Rows = draft.Rows.AddRange(rows) }, rows.First().Uid, true);
    }

    public void Range(string key, string start, string step, string count)
    {
        if (!Pattern.Common.ContainsKey(key)) throw new ArgumentException("Выберите числовой параметр.");
        if (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ||
            size <= 0 || size > MaximumRows - Rows.Count) throw new ArgumentException($"Количество строк: 1…{MaximumRows - Rows.Count}.");
        static decimal Read(string raw)
        {
            if (CutParser.Exact(raw) is not decimal n || Math.Abs(n) > 1_000_000_000_000m || n.Scale > 12)
                throw new ArgumentException("Для диапазона нужны числа до 10¹², не более 12 десятичных знаков.");
            return n;
        }
        decimal first = Read(start), delta = Read(step);
        if (delta == 0) throw new ArgumentException("Шаг диапазона не должен равняться нулю.");
        List<BatchInput> lines = [];
        for (int i = 0; i < size; i++)
        {
            var value = first + i * delta;
            if (Math.Abs(value) > 1_000_000_000_000m) throw new ArgumentException("Диапазон выходит за пределы 10¹².");
            var line = BatchInput.New().With(key, CuttingWorkspace.Format(value));
            lines.Add(line with { Number = (Rows.Count + i + 1).ToString("000", CultureInfo.InvariantCulture) });
        }
        AddRows(lines);
    }

    public void Filter(string text, string status)
    {
        if (text.Length > 512 || !Filters.Any(c => c.Key == status)) throw new ArgumentException("Некорректный фильтр.");
        query = text.Trim();
        filter = status;
        ProjectRows(selected?.Uid);
        Changed(nameof(Query)); Changed(nameof(FilterKey));
    }
    private bool Matches(BatchRow row)
    {
        if (filter == "valid" && !row.IsValid || filter == "invalid" && row.IsValid ||
            filter == "warnings" && (!row.IsValid || row.Notices.Count == 0)) return false;
        return query.Length == 0 || string.Join(" ", row.Designation, row.Number, row.Name, row.Note, row.Details)
            .Contains(query, StringComparison.OrdinalIgnoreCase);
    }
    public void MarkVisible(bool value)
    {
        suppressMarks = true;
        try { foreach (var row in Visible) row.Checked = value; }
        finally { suppressMarks = false; MarkChanged(); }
    }
    private bool suppressMarks;
    internal void MarkChanged()
    {
        if (suppressMarks) return;
        Changed(nameof(CheckedVisible)); Changed(nameof(HiddenChecked)); Changed(nameof(Scope));
    }
    public void Bulk(string key, string text)
    {
        if (!IsTarget(key) || text.Length > 512) throw new ArgumentException("Проверьте поле и длину замены.");
        if (CheckedVisible == 0) throw new InvalidOperationException("Нет отмеченных видимых строк.");
        var rows = draft.Rows.ToBuilder();
        foreach (var row in Visible.Where(r => r.Checked)) rows[row.Position] = row.Item.With(key, text);
        Replace(draft with { Rows = rows.ToImmutable() });
    }

    private static string NewName(string text, IEnumerable<string> existing)
    {
        string name = text.Trim();
        var taken = existing.ToArray();
        if (taken.Length >= 32 || name.Length is 0 or > 64 || taken.Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Укажите новое имя до 64 знаков. В проекте до 32 записей каждого вида.");
        return name;
    }
    public void SaveView(string name)
    {
        var view = new BatchView(NewName(name, Views.Select(v => v.Name)), query, filter);
        Update(draft with { Views = draft.Views.Add(view) });
        Changed(nameof(Views));
    }
    public void ApplyView(string name)
    {
        var view = Views.SingleOrDefault(v => v.Name == name) ?? throw new ArgumentException("Выберите сохранённый вид.");
        Filter(view.Query, view.Status);
    }
    public void SavePattern(string name)
    {
        var template = new NamedPattern(NewName(name, Patterns), draft.Template);
        Update(draft with { Patterns = draft.Patterns.Add(template) });
        Changed(nameof(Patterns));
    }
    public void ApplyPattern(string name)
    {
        var pattern = draft.Patterns.SingleOrDefault(p => p.Name == name) ?? throw new ArgumentException("Выберите шаблон.");
        Replace(draft with { Template = pattern.Template, Rows = [] }, null, true);
    }

    private void ProjectRows(Guid? desired)
    {
        var visible = Rows.Where(Matches).ToArray();
        bool changed = !Visible.SequenceEqual(visible);
        Visible = changed ? visible : Visible;
        selected = Visible.FirstOrDefault(r => r.Uid == desired) ?? Visible.FirstOrDefault();
        if (changed) Changed(nameof(Visible));
        Changed(nameof(Selected)); Changed(nameof(HasSelection)); Changed(nameof(CanDuplicate)); Changed(nameof(Summary)); MarkChanged();
    }
    private void Rebuild(Guid? desired = null)
    {
        desired ??= selected?.Uid;
        var marked = Rows.Where(r => r.Checked).Select(r => r.Uid).ToHashSet();
        Columns = Pattern.Columns();
        units = Columns.ToDictionary(c => c.Key, c => c.Unit);
        Targets = [new("$designation", "Обозначение"), new("$number", "Исполнение"), new("$name", "Наименование"),
            new("$note", "Примечание"), new("$quantity", "Количество"), .. Columns.Select(c => new Choice(c.Key, c.Label))];
        var session = commonSession = new object();
        Common = Columns.Select(c =>
        {
            string value = Pattern.Common[c.Key];
            return new Field(c.Key, c.Label, c.Unit, () => value, s =>
            {
                if (!ReferenceEquals(session, commonSession) || !Pattern.Common.ContainsKey(c.Key) ||
                    s.Length > ExpressionEngine.MaxExpressionChars) return;
                value = s;
                var pattern = Pattern with { Common = Pattern.Common.SetItem(c.Key, s) };
                Update(draft with { Template = pattern });
                Prepare();
                foreach (var row in Rows)
                    if (!row.Item.Overrides.ContainsKey(c.Key)) row.Evaluate();
                RowUpdated();
            }, limit: ExpressionEngine.MaxExpressionChars);
        }).ToArray();
        Prepare();
        Rows = draft.Rows.Select((input, i) => new BatchRow(this, input, i)).ToArray();
        suppressMarks = true;
        try { foreach (var row in Rows) row.Checked = marked.Contains(row.Uid); }
        finally { suppressMarks = false; }
        ProjectRows(desired);
        Recalculated?.Invoke();
        Changed(string.Empty);
    }
    private void Prepare() => CommonExpressions = Columns.Select(c => c.Expression(Pattern.Common[c.Key])).ToArray();
    private void Replace(BatchDraft next, Guid? focus = null, bool resetFilter = false)
    {
        if (resetFilter) { query = ""; filter = "all"; }
        Update(next);
        Rebuild(focus);
    }
    private void Update(BatchDraft next)
    {
        draft = next;
        record(next);
    }
    internal bool Edit(BatchRow source, BatchInput updated)
    {
        if (source.Position >= Rows.Count || !ReferenceEquals(Rows[source.Position], source)) return false;
        Update(draft with { Rows = draft.Rows.SetItem(source.Position, updated) });
        return true;
    }
    internal void RowUpdated()
    {
        ProjectRows(selected?.Uid);
        Recalculated?.Invoke();
    }
}
