using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using BendCalc.Optimization;
using BendCalc.Calculations;

namespace BendCalc.Desktop.Presentation;

internal sealed record BlankOrigin(string Method, string Version, string Form, CalculationStatus Status, double Axis,
    double? Correction, double Allowances, double Blank, BatchCutSource? Batch = null);

internal sealed record CutInput(string Id, string Material, string Condition, string Profile, string Length,
    string Quantity, bool Confirmed = false, string Price = "", bool Remnant = false, string Start = "", string End = "", BlankOrigin? Origin = null);

internal sealed record CutDraft(string Version, ImmutableArray<CutInput> Demands, ImmutableArray<CutInput> Stock,
    string Kerf, string Threshold, CuttingObjective Objective, string Currency, string NodeLimit, bool IsExample)
{
    public static CutDraft Empty { get; } = new(CuttingResult.MethodVersion, [], [], "", "",
        CuttingObjective.PurchasedLength, "RUB", "250000", false);

    // CUT-2: each objective selects a different stock row. Example only, never inserted into a new job.
    public static CutDraft Sample() => Empty with
    {
        Demands = [new("d", "Ст3", "ГК", "круг 12", "60", "1", true),
            new("e", "Ст3", "ГК", "круг 12", "35", "1", true)],
        Stock = [new("S", "Ст3", "ГК", "круг 12", "102", "1", false, "9", false, "1", "1"),
            new("T", "Ст3", "ГК", "круг 12", "112", "1", false, "5", false, "1", "1"),
            new("R", "Ст3", "ГК", "круг 12", "132", "1", false, "13", false, "1", "1")],
        Kerf = "2", Threshold = "20", IsExample = true
    };

    public void Validate()
    {
        static bool Ok(string? value, int max = 64) => value != null && value.Length <= max && !value.Any(char.IsControl);
        if (Version != CuttingResult.MethodVersion || !Enum.IsDefined(Objective) || !Ok(Currency, 3) ||
            !Ok(Kerf) || !Ok(Threshold) || !Ok(NodeLimit) || Demands.IsDefault || Stock.IsDefault ||
            Demands.Length > CuttingStockSolver.MaxRows || Stock.Length > CuttingStockSolver.MaxRows)
            throw new FormatException("Несовместимый формат задания раскроя.");
        foreach (var item in Demands.Concat(Stock))
            if (item == null || !Ok(item.Id, 256) || !Ok(item.Material, 256) || !Ok(item.Condition, 256) ||
                !Ok(item.Profile, 256) || !Ok(item.Length) || !Ok(item.Quantity) || !Ok(item.Start) ||
                !Ok(item.End) || !Ok(item.Price))
                throw new FormatException("Повреждена строка задания раскроя.");
        var attached = new HashSet<Guid>();
        if (Stock.Any(x => x.Origin != null))
            throw new FormatException("Склад не может содержать ссылку на заготовку.");
        foreach (var item in Demands)
        {
            if (item.Origin?.Batch is { } link && (IsExample || link.Uid == Guid.Empty || !attached.Add(link.Uid) ||
                link.Fingerprint is not { Length: 64 } || !link.Fingerprint.All(Uri.IsHexDigit) || !item.Confirmed ||
                item.Id.Trim() == "" || item.Material.Trim() == "" || item.Condition.Trim() == "" || item.Profile.Trim() == "" ||
                CutParser.Exact(item.Length) is not > 0m ||
                !int.TryParse(item.Quantity, NumberStyles.None, CultureInfo.InvariantCulture, out int quantity) ||
                quantity is <= 0 or > CuttingStockSolver.MaxPieces))
                throw new FormatException("Недопустимая связь с исполнением.");
            if (item.Origin is { } source && (source.Method != BlankCalculator.Method.Id ||
                source.Version != BlankCalculator.Method.Version || !Ok(source.Form, 120) ||
                source.Status is not (CalculationStatus.Geometric or CalculationStatus.Profiled) ||
                source.Blank <= 0 || Numbers.Parse(item.Length) != source.Blank ||
                (source.Status == CalculationStatus.Profiled) != source.Correction.HasValue))
                throw new FormatException("Не согласована связь потребности со снимком заготовки.");
        }
    }
}

public sealed class CutRow : Observable
{
    private CutInput row;
    private readonly Action<CutInput> onEdit;
    internal CutRow(CutInput initial, Action<CutInput> edit) { row = initial; onEdit = edit; }

    private void Update(CutInput next, [CallerMemberName] string name = "")
    {
        if (IsLinked || row == next) return;
        bool confirmationChanged = row.Confirmed != next.Confirmed;
        row = next;
        onEdit(next);
        Changed(name);
        if (confirmationChanged && name != nameof(Confirmed)) Changed(nameof(Confirmed));
    }

    public string Id { get => row.Id; set => Update(row with { Id = value ?? "" }); }
    public string Material { get => row.Material; set => Update(row with { Material = value ?? "" }); }
    public string Condition { get => row.Condition; set => Update(row with { Condition = value ?? "" }); }
    public string Profile { get => row.Profile; set => Update(row with { Profile = value ?? "" }); }
    public bool IsLinked => row.Origin?.Batch != null;
    public bool CanEdit => !IsLinked;
    public bool IsStale { get; private set; }
    internal bool CheckSource(bool stale)
    {
        if (IsStale == stale) return false;
        IsStale = stale;
        Changed(nameof(IsStale)); Changed(nameof(Confirmed)); Changed(nameof(Source));
        return true;
    }
    public string Source => row.Origin is not { } source ? "Вручную" :
        (IsStale ? "Устарело · " : IsLinked ? "Ведомость · " : "Снимок · ") +
        $"{source.Method}/{source.Version} · {source.Form} · " +
        (source.Status == CalculationStatus.Profiled ? "по поправке" : "оценка без поправки");
    public string Length
    {
        get => row.Length;
        set
        {
            if (IsLinked || value == row.Length) return;
            Update(row with { Length = value ?? "", Confirmed = false, Origin = null });
            Changed(nameof(Source));
        }
    }
    public string Quantity { get => row.Quantity; set => Update(row with { Quantity = value ?? "" }); }
    public bool Confirmed { get => !IsStale && row.Confirmed; set => Update(row with { Confirmed = value }); }
    public string Price { get => row.Price; set => Update(row with { Price = value ?? "" }); }
    public bool Remnant { get => row.Remnant; set => Update(row with { Remnant = value }); }
    public string Start { get => row.Start; set => Update(row with { Start = value ?? "" }); }
    public string End { get => row.End; set => Update(row with { End = value ?? "" }); }
}

internal static class CutParser
{
    // Decimal.TryParse rounds an oversized mantissa. Compare against the normalised input
    // before passing anything to the optimizer: a lost digit can change a flush fit.
    internal static decimal? Exact(string input)
    {
        var s = input.Trim().Replace(',', '.');
        if (s.Length is 0 or > 64 || s.EndsWith('.') || !decimal.TryParse(s, NumberStyles.AllowDecimalPoint |
            NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) return null;
        var halves = s.TrimStart('+', '-').Split('.');
        var whole = halves[0].TrimStart('0');
        var fraction = halves.Length == 2 ? halves[1].TrimEnd('0') : "";
        var normal = (whole == "" ? "0" : whole) + (fraction == "" ? "" : "." + fraction);
        return Math.Abs(number).ToString("0.############################", CultureInfo.InvariantCulture) == normal ? number : null;
    }

    public static CuttingRequest? Parse(CutDraft draft, List<string> problems)
    {
        decimal Read(string s, string field)
        {
            if (Exact(s) is decimal value) return value;
            problems.Add($"CUT_NUMBER · {field}: введите точное десятичное число без разделителей тысяч.");
            return 0;
        }
        int Count(string s, string field)
        {
            if (int.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)) return value;
            problems.Add($"CUT_QUANTITY · {field}: введите целое количество.");
            return 0;
        }
        var kerf = Read(draft.Kerf, "Пропил");
        var threshold = Read(draft.Threshold, "Порог возврата");
        if (!long.TryParse(draft.NodeLimit.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var nodes))
            problems.Add("CUT_LIMIT · Лимит поиска: требуется неотрицательное целое число.");
        static StockKey Key(CutInput row) => new(row.Material.Trim(), row.Condition.Trim(), row.Profile.Trim());
        var orders = draft.Demands.Select((row, index) => new CutDemand(row.Id.Trim(), Key(row),
            Read(row.Length, $"Потребность {index + 1} · длина"), Count(row.Quantity, $"Потребность {index + 1}"),
            !row.Confirmed ? BlankState.Partial :
                row.Origin?.Status == CalculationStatus.Profiled ? BlankState.Profiled : BlankState.Geometric)).ToArray();
        var stock = draft.Stock.Select((row, index) => new StockItem(row.Id.Trim(), Key(row),
            Read(row.Length, $"Склад {index + 1} · длина"), Count(row.Quantity, $"Склад {index + 1}"),
            Read(row.Price, $"Склад {index + 1} · цена"), row.Remnant ? StockOrigin.Remnant : StockOrigin.Purchase,
            Read(row.Start, $"Склад {index + 1} · начало"), Read(row.End, $"Склад {index + 1} · конец"))).ToArray();
        return problems.Count == 0 ? new(orders, stock, kerf, threshold, draft.Objective, draft.Currency.Trim(), nodes) : null;
    }
}
