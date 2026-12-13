namespace BendCalc.Optimization;

/// <summary>Independent subproblem for one material, condition and profile.</summary>
internal sealed class CuttingSearch
{
    internal sealed record Outcome(CutBar[] Bars, CutShortage[] Unfilled, CuttingStop Stop);

    internal sealed class Budget(long limit)
    {
        internal long Visited { get; private set; }

        internal bool TryVisit()
        {
            if (Visited == limit)
                return false;
            Visited++;
            return true;
        }
    }

    private readonly record struct Score(decimal Purchased, decimal Cost, decimal Loss)
    {
        internal (decimal, decimal, decimal) Rank(CuttingObjective objective) => objective switch
        {
            CuttingObjective.PurchasedLength => (Purchased, Cost, Loss),
            CuttingObjective.Cost => (Cost, Purchased, Loss),
            CuttingObjective.IrrecoverableWaste => (Loss, Purchased, Cost),
            _ => throw new ArgumentOutOfRangeException(nameof(objective))
        };

        internal Score Open(StockItem item) => new(
            Purchased + (item.Origin == StockOrigin.Purchase ? item.LengthMm : 0),
            Cost + item.CostPerBar, Loss + item.StartTrimMm + item.EndTrimMm);
    }

    // Remaining excludes all actual kerfs, including the separation from a nonempty tail.
    // This makes the next operation depend only on remaining length, not on the history.
    private readonly record struct End(decimal Remaining, int Cuts)
    {
        internal static End Initial(StockItem item) =>
            new(item.LengthMm - item.StartTrimMm - item.EndTrimMm, 0);

        internal bool Place(decimal length, decimal kerf, out End next)
        {
            decimal gap = Remaining - length;
            if (gap == 0)
            {
                next = new(0, Cuts);
                return true;
            }
            if (gap < kerf)
            {
                next = default;
                return false;
            }
            next = new(gap - kerf, Cuts + 1);
            return true;
        }
    }

    private sealed class Bar(StockItem stock, int ordinal)
    {
        internal End End = End.Initial(stock);
        internal readonly List<CutPiece> Pieces = [];

        internal CutBar Freeze(CuttingRequest rules)
        {
            decimal back = End.Remaining >= rules.MinimumReturnMm ? End.Remaining : 0;
            return new(stock, ordinal, Array.AsReadOnly(Pieces.ToArray()), rules.KerfMm, End.Cuts,
                back, End.Remaining - back);
        }
    }

    private readonly CuttingRequest job;
    private readonly Budget budget;
    private readonly CancellationToken token;
    private readonly StockItem[] stock;
    private readonly CutPiece[] parts;
    private readonly List<Bar> bars = [];
    private readonly int[] quantitiesUsed;

    internal CuttingSearch(CuttingRequest job, IEnumerable<CutDemand> demands, IEnumerable<StockItem> items,
        Budget budget, CancellationToken token)
    {
        this.job = job;
        this.token = token;
        this.budget = budget;
        stock = items.Where(s => s.Quantity > 0)
            .OrderBy(s => new Score().Open(s).Rank(job.Objective))
            .ThenBy(s => s.LengthMm).ThenBy(s => s.Id, StringComparer.Ordinal).ToArray();
        quantitiesUsed = new int[stock.Length];
        parts = demands.OrderByDescending(p => p.LengthMm).ThenBy(p => p.Id, StringComparer.Ordinal)
            .SelectMany(row => Enumerable.Range(1, row.Quantity)
                .Select(i => new CutPiece(row.Id, i, row.LengthMm))).ToArray();
    }

    private CutBar[]? incumbent;
    private Score best;

    internal Outcome Run()
    {
        var initial = BestFit();
        if (initial.Unfilled.Length > 0 && ProvesShortage())
            return initial with { Stop = CuttingStop.Complete };
        if (parts.Length > CuttingStockSolver.ExactGroupLimit)
            return initial with { Stop = CuttingStop.PieceLimit };
        if (budget.Visited == job.NodeLimit)
            return initial;
        if (initial.Unfilled.Length == 0)
        {
            incumbent = initial.Bars;
            best = new(incumbent.Sum(b => b.PurchasedMm), incumbent.Sum(b => b.Stock.CostPerBar),
                incumbent.Sum(b => b.IrrecoverableWasteMm));
        }

        bars.Clear();
        Array.Clear(quantitiesUsed);
        bool proved = Explore(0, default);
        CuttingStop stop = proved ? CuttingStop.Complete : CuttingStop.NodeLimit;
        return incumbent is null ? initial with { Stop = stop } : new(incumbent, [], stop);
    }

    // Two inexpensive proofs independent of the search budget: even without separation
    // losses the physical supply is too short, or some blank cannot fit any empty bar.
    // A forbidden sliver cannot accommodate another part plus its own full separator.
    private bool ProvesShortage()
    {
        if (stock.Length == 0)
            return true;
        var capacities = new HashSet<decimal>();
        decimal required = parts.Sum(p => p.LengthMm);
        decimal longest = 0;
        foreach (var item in stock)
        {
            token.ThrowIfCancellationRequested();
            decimal capacity = End.Initial(item).Remaining;
            capacities.Add(capacity);
            longest = Math.Max(longest, capacity);
            // No feasible plan opens more bars than the number of requested blanks.
            decimal possible = capacity * Math.Min(item.Quantity, parts.Length);
            required -= Math.Min(required, possible);
        }
        if (required > 0)
            return true;
        foreach (var part in parts)
        {
            token.ThrowIfCancellationRequested();
            if (!capacities.Contains(part.LengthMm) && longest - part.LengthMm < job.KerfMm)
                return true;
        }
        return false;
    }

    // Every feasible partition can process the parts in this fixed order. When a bar
    // still has further parts, its next internal separation must already fit. We try
    // every compatible open capacity and one new bar per still available stock position.
    // Identical remaining ends within this key are interchangeable: opening cost and
    // trim are sunk, and all future increments depend only on remaining length.
    //
    // Returns true only after all branches have been exhausted or soundly bounded.
    // The recursion depth is capped before entry; quantity never controls stack depth.
    private bool Explore(int index, Score bound)
    {
        token.ThrowIfCancellationRequested();
        if (incumbent != null && bound.Rank(job.Objective).CompareTo(best.Rank(job.Objective)) >= 0)
            return true;

        if (index == parts.Length)
        {
            // A small tail can become product later. It must NOT be counted as irreversible
            // waste in an intermediate bound, only as a final loss once the bar is closed.
            decimal scrap = 0;
            foreach (var bar in bars)
                if (bar.End.Remaining < job.MinimumReturnMm)
                    scrap += bar.End.Remaining;
            var score = bound with { Loss = bound.Loss + scrap };
            if (incumbent is null || score.Rank(job.Objective).CompareTo(best.Rank(job.Objective)) < 0)
            {
                incumbent = Snapshot();
                best = score;
            }
            return true;
        }

        var part = parts[index];
        var seenEnds = new HashSet<decimal>();
        for (int b = 0; b < bars.Count; b++)
        {
            token.ThrowIfCancellationRequested();
            if (!budget.TryVisit())
                return false;
            var bar = bars[b];
            if (seenEnds.Add(bar.End.Remaining) && !TryPlacement(bar, part, index, bound))
                return false;
        }
        for (int s = 0; s < stock.Length; s++)
        {
            token.ThrowIfCancellationRequested();
            if (!budget.TryVisit())
                return false;
            var item = stock[s];
            if (quantitiesUsed[s] == item.Quantity)
                continue;

            var bar = new Bar(item, ++quantitiesUsed[s]);
            bars.Add(bar);
            bool searched = TryPlacement(bar, part, index, bound.Open(item));
            bars.RemoveAt(bars.Count - 1);
            quantitiesUsed[s]--;
            if (!searched)
                return false;
        }
        return true;
    }

    private bool TryPlacement(Bar bar, CutPiece part, int index, Score bound)
    {
        var previous = bar.End;
        if (!previous.Place(part.LengthMm, job.KerfMm, out var next))
            return true;
        if (next.Cuts > previous.Cuts)
            bound = bound with { Loss = bound.Loss + job.KerfMm };
        bar.Pieces.Add(part);
        bar.End = next;
        bool searched = Explore(index + 1, bound);
        bar.Pieces.RemoveAt(bar.Pieces.Count - 1);
        bar.End = previous;
        return searched;
    }

    // Deterministic best-fit-decreasing incumbent. Select an existing compatible bar before
    // considering a new one. A missed fit here proves neither optimality nor impossibility.
    private Outcome BestFit()
    {
        var available = new SortedSet<(decimal Remaining, int Index)>();
        var unfilled = new Dictionary<string, int>(StringComparer.Ordinal);
        decimal lastLength = 0;
        int candidate = -1;
        foreach (var part in parts)
        {
            token.ThrowIfCancellationRequested();
            if (lastLength != part.LengthMm)
            {
                // A rejected bar might fit a shorter blank, so reconsider all positions.
                lastLength = part.LengthMm;
                candidate = -1;
            }
            int index = FindExisting(available, part.LengthMm);
            if (index < 0)
            {
                candidate = ChooseStock(part.LengthMm, candidate);
                if (candidate == stock.Length)
                {
                    unfilled[part.DemandId] = unfilled.GetValueOrDefault(part.DemandId) + 1;
                    continue;
                }
                index = bars.Count;
                bars.Add(new(stock[candidate], ++quantitiesUsed[candidate]));
            }
            else
            {
                available.Remove((bars[index].End.Remaining, index));
            }

            var bar = bars[index];
            if (!bar.End.Place(part.LengthMm, job.KerfMm, out var next))
                throw new InvalidOperationException("Выбрана позиция без места для заготовки.");
            bar.Pieces.Add(part);
            bar.End = next;
            if (next.Remaining > 0)
                available.Add((next.Remaining, index));
        }
        return new(Snapshot(), unfilled.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new CutShortage(p.Key, p.Value)).ToArray(), CuttingStop.NodeLimit);
    }

    // Reuse the ranked choice for identical blanks until that stock position is exhausted.
    // For purchases/price, the stock order already ranks the incremental charge. For waste
    // account also for the actual blade pass and any undersized tail if this bar closed now.
    // This is a heuristic only; the exact search never prunes on the provisional tail.
    private int ChooseStock(decimal length, int previous)
    {
        if (previous == stock.Length ||
            (previous >= 0 && quantitiesUsed[previous] < stock[previous].Quantity))
            return previous;

        bool minimizeWaste = job.Objective == CuttingObjective.IrrecoverableWaste;
        int selected = stock.Length;
        decimal leastLoss = decimal.MaxValue;
        for (int i = minimizeWaste ? 0 : previous + 1; i < stock.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = stock[i];
            if (quantitiesUsed[i] == item.Quantity ||
                !End.Initial(item).Place(length, job.KerfMm, out var next))
                continue;
            if (!minimizeWaste)
                return i;
            decimal loss = item.StartTrimMm + item.EndTrimMm + (next.Cuts > 0 ? job.KerfMm : 0);
            if (next.Remaining < job.MinimumReturnMm)
                loss += next.Remaining;
            if (loss < leastLoss)
            {
                selected = i;
                leastLoss = loss;
                if (loss == 0)
                    break;
            }
        }
        return selected;
    }

    private int FindExisting(SortedSet<(decimal Remaining, int Index)> available, decimal length)
    {
        if (available.Count == 0 || available.Max.Remaining < length)
            return -1;
        var first = available.GetViewBetween((length, -1), available.Max).Min;
        if (first.Remaining == length || first.Remaining - length >= job.KerfMm)
            return first.Index;
        // The best nominal fit leaves a sliver narrower than a kerf. Skip the entire
        // forbidden interval. Check the bound by subtraction before adding two decimals.
        if (available.Max.Remaining - length < job.KerfMm)
            return -1;
        return available.GetViewBetween((length + job.KerfMm, -1), available.Max).Min.Index;
    }

    private CutBar[] Snapshot()
    {
        var result = new CutBar[bars.Count];
        for (int i = 0; i < result.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            result[i] = bars[i].Freeze(job);
        }
        return result;
    }
}
