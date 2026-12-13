namespace BendCalc.Optimization;

/// <summary>
/// CALC-CUT-1D / REQ-15-01…05. Самостоятельный одномерный расчёт, не траектория станка.
/// В пределах задания задаётся одна валюта без пересчёта и точные размеры в миллиметрах.
/// Возвращаемая карта не изменяет склад. Вызовы не разделяют состояние поиска.
/// </summary>
public static class CuttingStockSolver
{
    public const int MaxRows = 10_000;
    public const int MaxPieces = 100_000;
    public const int ExactGroupLimit = 96;

    /// <summary>Отмена выдаёт OperationCanceledException, не статус невозможности раскроя.</summary>
    public static CuttingResult Solve(CuttingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var input = CuttingValidation.Read(request, cancellationToken);
        string currency = request.Currency ?? "";
        string unit = request.Objective == CuttingObjective.Cost ? currency : "мм";
        var issues = input.Issues;
        var accepted = Array.AsReadOnly(input.Demands);
        if (issues.Count > 0)
            return new(CuttingStatus.InvalidInput, CuttingStop.InvalidInput, request.Objective, unit, null,
                currency, request.KerfMm, request.MinimumReturnMm, [], null, accepted, [], issues.AsReadOnly(), 0);

        var budget = new CuttingSearch.Budget(request.NodeLimit);
        var bars = new List<CutBar>();
        var unfilled = new List<CutShortage>();
        var stock = input.Stock.ToLookup(s => s.Key);
        var stop = CuttingStop.Complete;
        bool impossible = false;
        // No stock can be transferred between keys. All three objectives are additive,
        // hence independent minima suffice for a global optimum.
        foreach (var group in input.Demands.GroupBy(p => p.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var inventory = stock[group.Key];
            var result = new CuttingSearch(request, group, inventory, budget, cancellationToken).Run();
            stop |= result.Stop;
            bars.AddRange(result.Bars);
            if (result.Unfilled.Length == 0)
                continue;

            impossible |= result.Stop == CuttingStop.Complete;
            unfilled.AddRange(result.Unfilled);
            ExplainShortages(request, group, inventory, result, issues, cancellationToken);
        }
        if (stop.HasFlag(CuttingStop.NodeLimit))
            issues.Add(new("CUT_NODE_LIMIT", "Достигнут лимит вариантов точного поиска.", CuttingScope.Search));
        if (stop.HasFlag(CuttingStop.PieceLimit))
            issues.Add(new("CUT_GROUP_LIMIT", $"В одной группе более {ExactGroupLimit} заготовок: применена эвристика.", CuttingScope.Search));

        var status = unfilled.Count == 0
            ? stop == CuttingStop.Complete ? CuttingStatus.Optimal : CuttingStatus.Feasible
            : impossible ? CuttingStatus.Infeasible : CuttingStatus.Indeterminate;
        var totals = Audit(input, request, bars, unfilled, cancellationToken);
        decimal? value = unfilled.Count == 0 ? request.Objective switch
        {
            CuttingObjective.PurchasedLength => totals.PurchasedMm,
            CuttingObjective.Cost => totals.Cost,
            CuttingObjective.IrrecoverableWaste => totals.IrrecoverableWasteMm,
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        } : null;
        cancellationToken.ThrowIfCancellationRequested();
        return new(status, stop, request.Objective, unit, value, currency, request.KerfMm,
            request.MinimumReturnMm, bars.AsReadOnly(), totals, accepted, unfilled.AsReadOnly(),
            issues.AsReadOnly(), budget.Visited);
    }

    private static void ExplainShortages(CuttingRequest job, IEnumerable<CutDemand> demands,
        IEnumerable<StockItem> inventory, CuttingSearch.Outcome result, List<CuttingDiagnostic> issues,
        CancellationToken token)
    {
        var order = demands.ToDictionary(d => d.Id, StringComparer.Ordinal);
        var capacities = inventory.Where(s => s.Quantity > 0)
            .Select(s => s.LengthMm - s.StartTrimMm - s.EndTrimMm)
            .Concat(result.Bars.Select(b => b.WasteTailMm + b.ReusableMm))
            .Distinct().Order().ToArray();
        // A missing internal separator can also leave the final blank short: compare with
        // the tail before the preceding separation, even when the current tail is shorter.
        var beforeSeparation = result.Bars
            .Where(b => b.SeparationCuts == b.Pieces.Count)
            .Select(b => b.WasteTailMm + b.ReusableMm + b.KerfMm)
            .Distinct().Order().ToArray();
        foreach (var shortage in result.Unfilled)
        {
            token.ThrowIfCancellationRequested();
            string id = shortage.DemandId;
            decimal length = order[id].LengthMm;
            if (capacities.Length == 0)
            {
                issues.Add(new("CUT_INCOMPATIBLE", "Нет доступных хлыстов того же материала, состояния и сортамента.", CuttingScope.Demand, id));
                continue;
            }

            int position = Array.BinarySearch(capacities, length);
            int larger = position < 0 ? ~position : position + 1;
            int tail = Array.BinarySearch(beforeSeparation, length);
            if (tail < 0)
                tail = ~tail;
            bool shortSeparator = tail < beforeSeparation.Length && beforeSeparation[tail] - length < job.KerfMm;
            if (shortSeparator || (larger < capacities.Length && capacities[larger] - length < job.KerfMm))
                issues.Add(new("CUT_KERF", "На одной из позиций не хватает места для полного пропила. Подрезка и изменение торцовки автоматически не допускаются.", CuttingScope.Demand, id));

            string message = result.Stop == CuttingStop.Complete
                ? $"Полное покрытие группы невозможно. В показанной карте не размещено: {shortage.Quantity}."
                : $"В текущей карте не размещено: {shortage.Quantity}. Невозможность раскроя не доказана.";
            issues.Add(new("CUT_UNFILLED", message, CuttingScope.Demand, id));
        }
    }

    // Independently reconstruct the balance from each finished map, not the search bound.
    // A broken internal invariant must fail closed instead of publishing an unreliable plan.
    private static CuttingTotals Audit(CuttingValidation.Input input, CuttingRequest job,
        List<CutBar> bars, List<CutShortage> missing, CancellationToken token)
    {
        var physical = new HashSet<(string, int)>();
        var produced = new HashSet<(string, int)>();
        var order = input.Demands.ToDictionary(d => d.Id, StringComparer.Ordinal);
        var inventory = input.Stock.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var outstanding = input.Demands.ToDictionary(d => d.Id, d => d.Quantity, StringComparer.Ordinal);
        decimal stockMm = 0, boughtMm = 0, productMm = 0, trimMm = 0, kerfMm = 0, returnMm = 0, scrapMm = 0, cost = 0;
        int cuts = 0, separators = 0, bought = 0;
        foreach (var bar in bars)
        {
            token.ThrowIfCancellationRequested();
            var stock = inventory[bar.Stock.Id];
            if (stock != bar.Stock || bar.StockOrdinal < 1 || bar.StockOrdinal > stock.Quantity ||
                !physical.Add((stock.Id, bar.StockOrdinal)) || bar.Pieces.Count == 0)
                throw new InvalidOperationException("Нарушена доступность исходных хлыстов.");

            decimal product = 0;
            foreach (var piece in bar.Pieces)
            {
                token.ThrowIfCancellationRequested();
                var row = order[piece.DemandId];
                if (row.Key != stock.Key || piece.Ordinal < 1 || piece.Ordinal > row.Quantity ||
                    row.LengthMm != piece.LengthMm || !produced.Add((row.Id, piece.Ordinal)))
                    throw new InvalidOperationException("Состав карты не соответствует заказу.");
                outstanding[row.Id]--;
                product += piece.LengthMm;
            }

            decimal free = stock.LengthMm - bar.TrimMm - product - (bar.Pieces.Count - 1) * job.KerfMm;
            int requiredCuts = bar.Pieces.Count - (free == 0 ? 1 : 0);
            if (free < 0 || (free > 0 && free < job.KerfMm) || bar.KerfMm != job.KerfMm ||
                bar.SeparationCuts != requiredCuts || bar.WasteTailMm < 0 || bar.ReusableMm < 0 ||
                (bar.WasteTailMm > 0 && bar.WasteTailMm >= job.MinimumReturnMm) ||
                (bar.ReusableMm > 0 && bar.ReusableMm < job.MinimumReturnMm) ||
                (bar.WasteTailMm > 0 && bar.ReusableMm > 0) ||
                stock.LengthMm != product + bar.TrimMm + bar.KerfLossMm + bar.ReusableMm + bar.WasteTailMm)
                throw new InvalidOperationException("Нарушен баланс длины отдельного хлыста.");

            stockMm += stock.LengthMm;
            boughtMm += bar.PurchasedMm;
            if (stock.Origin == StockOrigin.Purchase)
                bought++;
            productMm += product;
            trimMm += bar.TrimMm;
            kerfMm += bar.KerfLossMm;
            returnMm += bar.ReusableMm;
            scrapMm += bar.WasteTailMm;
            cost += stock.CostPerBar;
            cuts += bar.CutCount;
            separators += bar.SeparationCuts;
        }
        foreach (var row in missing)
        {
            if (row.Quantity <= 0 || outstanding[row.DemandId] != row.Quantity)
                throw new InvalidOperationException("Неверное незакрытое количество.");
            outstanding[row.DemandId] = 0;
        }
        if (outstanding.Values.Any(x => x != 0))
            throw new InvalidOperationException("Спрос и суммарный выпуск не совпадают.");

        return new(stockMm, boughtMm, bought, productMm, trimMm, kerfMm, returnMm, scrapMm, cost, cuts, separators);
    }
}
