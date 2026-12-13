using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using BendCalc.Optimization;

namespace BendCalc.Desktop.Presentation;

public sealed class BarView(CutBar bar)
{
    public CutBar Bar => bar;
    private static string Mm(decimal length) => CuttingWorkspace.Format(length);
    public string Heading => $"{bar.Stock.Id} / {bar.StockOrdinal} · {(bar.Stock.Origin == StockOrigin.Remnant ? "остаток" : "закупка")}" +
        $" · {Mm(bar.Stock.LengthMm)} мм · {bar.Stock.Key.Material}, {bar.Stock.Key.Condition}, {bar.Stock.Key.Profile}";
    public string Content => string.Join("  |  ", bar.Pieces.Select(p => $"{p.DemandId} №{p.Ordinal}: {Mm(p.LengthMm)}"));
    public string Totals => $"Детали {Mm(bar.ProductMm)} · торцы {Mm(bar.Stock.StartTrimMm)} + {Mm(bar.Stock.EndTrimMm)}" +
        $" · пропилы {Mm(bar.KerfLossMm)} · возврат {Mm(bar.ReusableMm)} · обрезь {Mm(bar.WasteTailMm)} мм";
    public string Cuts => $"Резы: {bar.SeparationCuts} разделительных + {bar.FacingCuts} торцовочных. Цена хлыста: {Mm(bar.Stock.CostPerBar)}";
}

public sealed class CuttingWorkspace : Observable
{
    private CutDraft draft = CutDraft.Empty;
    private readonly Action<CutDraft> record;
    private CancellationTokenSource? pending;
    private string status = "Введите потребность и доступный склад.";
    private readonly BatchWorkspace batch;
    internal CuttingWorkspace(BatchWorkspace source, Action<CutDraft> recordChange)
    {
        batch = source;
        record = recordChange;
    }
    public IReadOnlyList<CutRow> Demands { get; private set; } = [];
    public IReadOnlyList<CutRow> Stock { get; private set; } = [];
    public IReadOnlyList<string> Issues { get; private set; } = [];
    public CuttingResult? Result { get; private set; }
    public IReadOnlyList<BarView> Bars { get; private set; } = [];
    public string Status => status;
    public bool IsRunning => pending != null;
    public bool HasStaleSources { get; private set; }
    public bool CanRun => !IsRunning && !HasStaleSources;
    public bool CanAddStock => Stock.Count < CuttingStockSolver.MaxRows;
    public bool CanAddDemand => Demands.Count < CuttingStockSolver.MaxRows;
    public bool IsExample => draft.IsExample;
    public bool HasData => draft != CutDraft.Empty;
    private const string ReviewLinks = "Есть устаревшие исполнения. Повторите перенос из ведомости, удалите строки либо явно отвяжите их и проверьте длину.";
    public string Origin => HasStaleSources ? ReviewLinks : draft.IsExample ? "Учебный набор CUT-2, не производственный заказ." :
        "Полные длины заготовок указываются явно. Частичные длины в расчёт не входят.";
    public string Method => $"{CuttingResult.MethodId} · {CuttingResult.MethodVersion}";
    public string Rule => CuttingResult.CutRule;
    public IReadOnlyList<Choice> Objectives { get; } = [
        new("PurchasedLength", "Минимум закупаемой длины"),
        new("Cost", "Минимум стоимости"), new("IrrecoverableWaste", "Минимум безвозвратных потерь")];
    public string Objective
    {
        get => draft.Objective.ToString();
        set { if (Enum.TryParse<CuttingObjective>(value, out var goal) && Enum.IsDefined(goal)) Edit(draft with { Objective = goal }); }
    }
    public string Kerf { get => draft.Kerf; set => Edit(draft with { Kerf = value ?? "" }); }
    public string Threshold { get => draft.Threshold; set => Edit(draft with { Threshold = value ?? "" }); }
    public string Currency { get => draft.Currency; set => Edit(draft with { Currency = value ?? "" }); }
    public string NodeLimit { get => draft.NodeLimit; set => Edit(draft with { NodeLimit = value ?? "" }); }
    public string ObjectiveText => Result?.ObjectiveValue is decimal v
        ? $"Цель: {Format(v)} {Result.ObjectiveUnit} · проверено вариантов: {Result.NodesVisited}"
        : Result is not null ? $"Цель не достигнута · проверено вариантов: {Result.NodesVisited}" : "";
    public string Totals
    {
        get
        {
            if (Result?.Totals is not { } t) return "";
            return $"{(Result.IsComplete ? "Итого" : "Неполная карта")} · {Result.Bars.Count} хлыстов, {Format(t.StockMm)} мм, " +
                $"в т. ч. закупка {t.PurchasedBars} шт. / {Format(t.PurchasedMm)} мм · стоимость {Format(t.Cost)} {Result.Currency}\n" +
                $"Детали {Format(t.ProductMm)} · торцовки {Format(t.TrimMm)} · пропилы {Format(t.KerfLossMm)}" +
                $" · возврат {Format(t.ReusableMm)} · непригодный остаток {Format(t.WasteTailMm)} мм\n" +
                $"Безвозвратно {Format(t.IrrecoverableWasteMm)} мм · резов {t.CutCount}" +
                $" ({t.SeparationCuts} разделительных, {t.FacingCuts} торцовочных)";
        }
    }
    internal static string Format(decimal value) => value.ToString("0.############################", Numbers.Russian);

    internal bool Import(CutInput item)
    {
        if (!CanAddDemand || IsExample || item.Origin is null || CutParser.Exact(item.Length) == null) return false;
        Edit(draft with { Demands = draft.Demands.Add(item) }, true);
        return true;
    }
    internal void ApplyTransfer(CutDraft snapshot) => Edit(snapshot, true);

    public void DetachDemand(int index)
    {
        if (index < 0 || index >= Demands.Count || !Demands[index].IsLinked) return;
        var detached = draft.Demands[index] with { Origin = null, Confirmed = false };
        Edit(draft with { Demands = draft.Demands.SetItem(index, detached) }, true);
    }

    public bool AddMatchingStock(int index)
    {
        if (!CanAddStock || index < 0 || index >= Demands.Count || Demands[index].IsStale) return false;
        var row = draft.Demands[index];
        if (string.IsNullOrWhiteSpace(row.Material) || string.IsNullOrWhiteSpace(row.Condition) ||
            string.IsNullOrWhiteSpace(row.Profile)) return false;
        var stock = new CutInput("", row.Material, row.Condition, row.Profile, "", "", Start: "0", End: "0");
        Edit(draft with { Stock = draft.Stock.Add(stock) }, true);
        return true;
    }

    internal void CheckSources()
    {
        bool stale = false, changed = false;
        if (draft.Demands.Any(d => d.Origin?.Batch != null))
        {
            var byId = batch.Rows.ToDictionary(r => r.Uid);
            for (int i = 0; i < Demands.Count; ++i)
            {
                var item = draft.Demands[i];
                if (item.Origin?.Batch is not { } source) continue;
                bool expired = !byId.TryGetValue(source.Uid, out var current) ||
                    current.CutCandidate.WithManualKey(item.Material, item.Condition).Item != item;
                changed |= Demands[i].CheckSource(expired);
                stale |= expired;
            }
        }
        if (!changed && HasStaleSources == stale) return;
        HasStaleSources = stale;
        Drop(stale ? ReviewLinks : "Источники сверены. Рассчитайте карту заново.");
        NotifyResult(); Changed(nameof(Origin)); Changed(nameof(HasStaleSources));
    }

    public void AddDemand()
    {
        if (CanAddDemand) Edit(draft with
            { Demands = draft.Demands.Add(new("", "", "", "", "", "1")) }, true);
    }
    public void AddStock()
    {
        if (CanAddStock) Edit(draft with
            { Stock = draft.Stock.Add(new("", "", "", "", "", "1", false, "", false, "0", "0")) }, true);
    }
    public void RemoveDemand(int index)
    {
        if (index >= 0 && index < Demands.Count)
            Edit(draft with { Demands = draft.Demands.RemoveAt(index) }, true);
    }
    public void RemoveStock(int index)
    {
        if (index >= 0 && index < Stock.Count)
            Edit(draft with { Stock = draft.Stock.RemoveAt(index) }, true);
    }
    public void Clear() => Edit(CutDraft.Empty, true);
    public void LoadExample() => Edit(CutDraft.Sample(), true);

    internal void Attach(CutDraft? content, bool force = false)
    {
        var next = content ?? CutDraft.Empty;
        if (!force && ReferenceEquals(next, draft)) return;
        Drop("Выполните расчёт по текущему заданию.");
        draft = next;
        Rebind();
        Changed(string.Empty);
    }

    private void Edit(CutDraft next, bool structure = false, [CallerMemberName] string property = "")
    {
        if (next == draft) return;
        Drop("Данные изменены. Выполните расчёт заново.");
        draft = next;
        if (structure) Rebind();
        record(next);
        if (structure) Changed(string.Empty);
        else
        {
            Changed(property);
            NotifyResult();
        }
    }
    private object session = new();
    private void Rebind()
    {
        session = new object();
        Demands = Bind(draft.Demands, false, session);
        Stock = Bind(draft.Stock, true, session);
        CheckSources();
    }
    private CutRow[] Bind(ImmutableArray<CutInput> source, bool stock, object currentSession) =>
        source.Select((original, index) => new CutRow(original, value =>
        {
            var rows = stock ? draft.Stock : draft.Demands;
            if (!ReferenceEquals(session, currentSession) || index >= rows.Length || !ReferenceEquals(rows[index], original)) return;
            original = value;
            Edit(stock ? draft with { Stock = rows.SetItem(index, value) }
                       : draft with { Demands = rows.SetItem(index, value) }, property: nameof(HasData));
        })).ToArray();

    public void Cancel()
    {
        if (pending == null) return;
        Drop("Расчёт отменён. Карта не опубликована.");
        NotifyResult();
    }

    private void Drop(string message)
    {
        var previous = pending;
        pending = null;
        previous?.Cancel();
        Result = null;
        Bars = [];
        Issues = [];
        status = message;
    }
    private void NotifyResult()
    {
        Changed(nameof(IsRunning)); Changed(nameof(CanRun)); Changed(nameof(Status)); Changed(nameof(Issues));
        Changed(nameof(Bars)); Changed(nameof(Result)); Changed(nameof(Totals)); Changed(nameof(ObjectiveText));
    }

    public async Task CalculateAsync(CancellationToken token = default)
    {
        CheckSources();
        if (HasStaleSources) { Drop(ReviewLinks); NotifyResult(); return; }
        Drop("Выполняется поиск карты раскроя…");
        var input = draft;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        pending = source;
        NotifyResult();
        try
        {
            var problems = new List<string>();
            var calculated = await Task.Run(() =>
            {
                var request = CutParser.Parse(input, problems);
                return request == null ? null : CuttingStockSolver.Solve(request, source.Token);
            }, source.Token);
            if (!ReferenceEquals(pending, source) || !ReferenceEquals(input, draft)) return;
            source.Token.ThrowIfCancellationRequested();
            Result = calculated;
            if (calculated == null)
            {
                status = "Не удалось прочитать исходные данные.";
                Issues = problems;
                return;
            }
            Bars = calculated.Bars.Select(x => new BarView(x)).ToArray();
            status = calculated.Status switch
            {
                CuttingStatus.Optimal => "Оптимум доказан. Заказ закрыт полностью.",
                CuttingStatus.Feasible => "Допустимая карта. Заказ закрыт, оптимальность не доказана.",
                CuttingStatus.Infeasible => "Полное покрытие невозможно при заданном складе.",
                CuttingStatus.Indeterminate => "Поиск ограничен. Невозможность полного покрытия не доказана.",
                _ => "Задание недействительно. Карта не построена."
            };
            if (calculated.Status == CuttingStatus.InvalidInput)
                status += $" Допустимых исполнений: {calculated.AcceptedDemands.Count} из {input.Demands.Length}; подмножество не оптимизировалось.";
            Issues = calculated.Diagnostics.Select(Explain)
                .Concat(calculated.Unfilled.Select(x => $"Не размещено: {x.DemandId} · {x.Quantity} шт.")).ToArray();
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            if (ReferenceEquals(pending, source)) status = "Расчёт отменён. Карта не опубликована.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArithmeticException or ArgumentException)
        {
            if (ReferenceEquals(pending, source))
            {
                Result = null;
                Bars = [];
                status = "Ошибка контрольной проверки. Карта не опубликована.";
                Issues = [ex.Message];
            }
        }
        finally
        {
            if (ReferenceEquals(pending, source))
            {
                pending = null;
                NotifyResult();
            }
        }
    }

    private static string Explain(CuttingDiagnostic d)
    {
        var scope = d.Scope switch
        {
            CuttingScope.Stock => "Склад", CuttingScope.Demand => "Потребность",
            CuttingScope.Search => "Поиск", _ => "Задание"
        };
        string row = d.RowIndex is int i ? $" №{i + 1}" : "";
        return $"{d.Code} · {scope}{row} {d.RowId}: {d.Message}";
    }
}
