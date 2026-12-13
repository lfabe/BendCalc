using System.Text.Json;
using BendCalc.Optimization;

namespace BendCalc.Optimization.UnitTests;

internal static class Program
{
    private static readonly StockKey MildSteel = new("Ст3", "горячекатаный", "круг 12");

    private static CutDemand Part(string id, decimal length, int count = 1) =>
        new(id, MildSteel, length, count, BlankState.Geometric);

    private static StockItem Bar(string id, decimal length, int count = 1, decimal price = 10) =>
        new(id, MildSteel, length, count, price, StockOrigin.Purchase);

    private static CuttingRequest Job(
        CutDemand[] demand, StockItem[] stock, decimal kerf = 0, decimal threshold = 10,
        CuttingObjective goal = CuttingObjective.PurchasedLength) =>
        new(demand, stock, kerf, threshold, goal);

    private static CuttingResult Solve(CuttingRequest job) => CuttingStockSolver.Solve(job);

    private static void Check(bool test, string message)
    {
        if (!test)
            throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual, string label)
    {
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{label}: {expected} != {actual}");
    }

    private static int Main()
    {
        (string Name, Action Run)[] checks =
        [
            ("TEST-15-01 invalid rows never silently removed", InvalidRows),
            ("TEST-15-01 material/condition/profile are independent", Compatibility),
            ("TEST-15-01 invalid requests have no plan", InvalidInput),
            ("TEST-15-02 flush end, gross facing, separation count", Flush),
            ("TEST-15-02 full blade required for finite gap", KerfGap),
            ("TEST-15-02 finite inventory bounds", Finite),
            ("TEST-15-03 three distinct objectives", Objectives),
            ("TEST-15-03 independent enumeration of assignments", VerifyOracle),
            ("TEST-15-03 equal optima and input order", Determinism),
            ("TEST-15-04 exact return threshold and conservation", Returns),
            ("TEST-15-04 remnant price is not double-purchased", Remnant),
            ("TEST-15-04 decimal precision and overflow guards", Precision),
            ("TEST-15-05 budget, incomplete search, exact rescue", Limits),
            ("TEST-15-05 large orders use bounded search", Large),
            ("TEST-15-05 pre-cancelled request", Cancellation),
            ("TEST-15-02/CUT-1 facing, blade and return", ReferenceBalance),
            ("TEST-15-03/CUT-2 one unique minimizer per objective", ReferenceObjectives),
            ("TEST-15-05/CUT-3 limited stock and complete search", ReferencePacking),
            ("TEST-15-04/CUT-4 8 parts and 4 bars, 0.01 mm grid", ReferenceDecimals),
            ("TEST-15-02 one missing internal kerf is diagnosed", MissingInternalKerf),
            ("TEST-15-05 simple proof despite exact search cutoff", CapacityProof),
            ("TEST-15-05 prefer lower losses on large repeated orders", LargeWaste),
            ("TEST-15-05 independent groups share a finite budget", SharedBudget),
        ];
        int failures = 0;
        foreach (var test in checks)
        {
            try
            {
                test.Run();
                Console.WriteLine($"PASS {test.Name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Name}: {ex}");
            }
        }
        Console.WriteLine($"F-15: {checks.Length - failures}/{checks.Length} passed; {failures} failed.");
        return failures == 0 ? 0 : 1;
    }

    private static void InvalidRows()
    {
        var valid = Part("ok", 100);
        var result = Solve(Job(
            [valid, Part("partial", 70) with { State = BlankState.Partial },
                Part("old", 90) with { State = BlankState.Archived }, Part("negative", 2, -2),
                Part("unknown", 3) with { State = (BlankState)990 }, Part("zero", 0),
                Part("ambiguous", 20), Part("ambiguous", 30)],
            [Bar("A", 700)]));
        Equal(CuttingStatus.InvalidInput, result.Status, "must not quote a subset");
        Equal(valid, result.AcceptedDemands.Single(), "valid for explicit resubmission");
        foreach (var id in new[] { "partial", "old", "negative", "unknown", "zero", "ambiguous" })
            Check(result.Diagnostics.Any(x => x.RowId == id), $"missing issue: {id}");
        Equal(0, result.Bars.Count, "no plan");
        Check(result.Totals is null && result.ObjectiveValue is null, "no misleading totals");
    }

    private static void Compatibility()
    {
        StockKey[] others =
        [
            MildSteel with { Material = "Ст20" },
            MildSteel with { Condition = "отожжённый" },
            MildSteel with { Profile = "круг 14" }
        ];
        foreach (var key in others)
        {
            var wrong = Bar("wrong", 1000) with { Key = key };
            var request = Job([Part("p", 100)], [wrong]);
            var blocked = Solve(request);
            Equal(CuttingStatus.Infeasible, blocked.Status, "no interchangeable bar");
            Equal(1, blocked.Unfilled.Single().Quantity, "uncovered");
            Check(blocked.Diagnostics.Any(x => x.RowId == "p"), "identify affected order row");
            var mixed = Solve(request with
            {
                Demands = [Part("p", 100), Part("q", 100) with { Key = key, State = BlankState.Profiled }],
                Stock = [wrong, Bar("right", 1000)]
            });
            Equal(CuttingStatus.Optimal, mixed.Status, "separate stock for each grade");
            Equal(2, mixed.Bars.Count, "can't mix on the same bar");
            foreach (var bar in mixed.Bars)
                Equal(bar.Stock.Id == "wrong" ? "q" : "p", bar.Pieces.Single().DemandId, "stock key");
        }
    }

    private static void InvalidInput()
    {
        var order = Job([Part("d", 100)], [Bar("a", 1000)]);
        foreach (var invalid in new[]
        {
            order with { Demands = [] }, order with { KerfMm = -1 },
            order with { MinimumReturnMm = -0.1m }, order with { Currency = "" },
            order with { NodeLimit = -1 }, order with { Objective = (CuttingObjective)999 },
            order with { Stock = [Bar("a", 100), Bar("a", 200)] },
            order with { Stock = [Bar("a", 100, -1)] },
            order with { Stock = [Bar("a", 100, price: -1)] },
            order with { Stock = [Bar("a", 100) with { Origin = (StockOrigin)999 }] },
            order with { Stock = [Bar("a", 100) with { StartTrimMm = 30, EndTrimMm = 70 }] },
            order with { Stock = [Bar("a", 100) with { StartTrimMm = -5 }] },
            order with { Stock = [Bar("a", 100) with { Key = MildSteel with { Profile = " " } }] },
            order with { Demands = [null!] }, order with { Stock = [null!] },
        })
        {
            var result = Solve(invalid);
            Equal(CuttingStatus.InvalidInput, result.Status, JsonSerializer.Serialize(invalid));
            Check(result.Diagnostics.Count > 0 && result.Bars.Count == 0, "structured validation");
        }
    }

    private static void Flush()
    {
        // 1020 = 5 + 500 + 3 + 501 + 11. No additional saw loss at the far face.
        var stock = Bar("s", 1020) with { StartTrimMm = 5, EndTrimMm = 11 };
        var result = Solve(Job([Part("p", 500), Part("q", 501)], [stock], 3));
        Equal(CuttingStatus.Optimal, result.Status, "flush");
        var bar = result.Bars.Single();
        Equal(1001m, bar.ProductMm, "net lengths");
        Equal(3m, bar.KerfLossMm, "only the internal gap");
        Equal(16m, bar.TrimMm, "gross trims");
        Equal(1, bar.SeparationCuts, "one part separation");
        Equal(3, bar.CutCount, "including two faces");
        Equal(0m, bar.WasteTailMm + bar.ReusableMm, "flush");
        Equal(19m, bar.IrrecoverableWasteMm, "loss");
        var single = Solve(Job([Part("d", 10)], [Bar("s", 10)], 3)).Bars.Single();
        Equal(0, single.CutCount, "already the right length");
    }

    private static void KerfGap()
    {
        var request = Job([Part("p", 100)], [Bar("s", 102)], 3);
        var result = Solve(request);
        Equal(CuttingStatus.Infeasible, result.Status, "2 mm cannot absorb a 3 mm kerf");
        Check(result.Diagnostics.Any(x => x.Code == "CUT_KERF" && x.RowId == "p"), "explain saw loss");
        var exactly = Solve(request with { Stock = [Bar("s", 103)] }).Bars.Single();
        Equal(1, exactly.SeparationCuts, "entire remaining end is the kerf");
        Equal(0m, exactly.ReusableMm + exactly.WasteTailMm, "nothing left");
        var over = Solve(Job([Part("d", 50, 2)], [Bar("s", 100)], 1));
        Equal(CuttingStatus.Infeasible, over.Status, "sum without the cut is not a fit");
        Equal(1, over.Unfilled.Single().Quantity, "one missing after greedy placement");
    }

    private static void Finite()
    {
        var request = Job([Part("x", 51, 3)], [Bar("s", 100, 2, 12.5m)]);
        var answer = Solve(request);
        Equal(CuttingStatus.Infeasible, answer.Status, "only two physical bars");
        Check(answer.ObjectiveValue is null, "partial map has no objective value");
        Equal(1, answer.Unfilled.Single().Quantity, "missing");
        Equal(2, answer.Bars.Count, "show partial placement");
        Equal(25m, answer.Totals!.Cost, "actual two bars");
        Equal(CuttingStatus.Infeasible, Solve(request with { Stock = [] }).Status, "empty inventory");
        Equal(CuttingStatus.Infeasible, Solve(request with { Stock = [Bar("a", 100, 0)] }).Status, "no availability");
    }

    private static void Objectives()
    {
        // One part 90. Three distinct minima: remnant gives zero purchase;
        // cheap bar costs 2; the 90 mm bar has no losses.
        var job = Job([Part("x", 90)],
            [Bar("free-stock", 95, price: 20) with { Origin = StockOrigin.Remnant },
                Bar("cheap", 105, price: 2), Bar("flush", 90, price: 8)], 2, 20);
        foreach (var point in new[]
        {
            (CuttingObjective.PurchasedLength, "free-stock", 0m, "мм"),
            (CuttingObjective.Cost, "cheap", 2m, "RUB"),
            (CuttingObjective.IrrecoverableWaste, "flush", 0m, "мм")
        })
        {
            var result = Solve(job with { Objective = point.Item1 });
            Equal(CuttingStatus.Optimal, result.Status, "proved");
            Equal(point.Item2, result.Bars.Single().Stock.Id, "chosen stock");
            Equal(point.Item3, result.ObjectiveValue, "objective");
            Equal(point.Item4, result.ObjectiveUnit, "unit");
        }
        // Minimizing the number of purchased bars instead of their length is wrong.
        var two = Solve(Job([Part("x", 40, 2)], [Bar("one", 100), Bar("two", 40, 2)], threshold: 100));
        Equal(80m, two.ObjectiveValue, "two short rods beat one long rod");
        Equal(2, two.Totals!.PurchasedBars, "bar count separate");
    }

    private static void VerifyOracle()
    {
        var random = new Random(1503);
        foreach (int trial in Enumerable.Range(0, 180))
        {
            int n = random.Next(1, 7);
            var parts = Enumerable.Range(0, n).Select(i => Part($"p{i}", random.Next(1, 13))).ToArray();
            var stock = Enumerable.Range(0, 3).Select(i => Bar(
                $"s{i}", random.Next(8, 29), i == 0 ? 2 : 1, random.Next(0, 20)) with
            {
                Origin = i == 2 ? StockOrigin.Remnant : StockOrigin.Purchase,
                StartTrimMm = random.Next(0, 3),
                EndTrimMm = random.Next(0, 3)
            }).ToArray();
            var job = Job(parts, stock, random.Next(0, 4), random.Next(0, 8));
            var oracle = ExhaustiveOracle.Minimum(job);
            foreach (var objective in Enum.GetValues<CuttingObjective>())
            {
                var plan = Solve(job with { Objective = objective });
                string label = $"case {trial}, {objective}: {JsonSerializer.Serialize(job)}";
                Equal(oracle is null ? CuttingStatus.Infeasible : CuttingStatus.Optimal, plan.Status, label);
                Equal(oracle?[objective], plan.ObjectiveValue, label);
                VerifyMap(job, plan);
            }
        }
    }

    private static void VerifyMap(CuttingRequest job, CuttingResult plan)
    {
        var inventory = new HashSet<(string Id, int Number)>();
        var pieces = new HashSet<(string Id, int Number)>();
        foreach (var bar in plan.Bars)
        {
            var stock = job.Stock.Single(x => x.Id == bar.Stock.Id);
            Check(bar.StockOrdinal > 0 && bar.StockOrdinal <= stock.Quantity, "inventory range");
            Check(inventory.Add((stock.Id, bar.StockOrdinal)), "stock not reused");
            foreach (var piece in bar.Pieces)
            {
                var row = job.Demands.Single(x => x.Id == piece.DemandId);
                Equal(row.Key, stock.Key, "material");
                Equal(row.LengthMm, piece.LengthMm, "length not modified");
                Check(piece.Ordinal > 0 && piece.Ordinal <= row.Quantity, "part range");
                Check(pieces.Add((piece.DemandId, piece.Ordinal)), "duplicate piece");
            }
            decimal product = bar.Pieces.Sum(p => p.LengthMm);
            decimal gross = stock.StartTrimMm + stock.EndTrimMm;
            decimal gap = stock.LengthMm - product - gross - (bar.Pieces.Count - 1) * job.KerfMm;
            int cuts = bar.Pieces.Count - (gap == 0 ? 1 : 0);
            Equal(cuts, bar.SeparationCuts, "blade passes");
            Equal(gross + product + cuts * job.KerfMm + bar.ReusableMm + bar.WasteTailMm,
                stock.LengthMm, "material conservation");
            Check(bar.ReusableMm >= 0 && bar.WasteTailMm >= 0, "nonnegative");
            Check(bar.ReusableMm == 0 || bar.ReusableMm >= job.MinimumReturnMm, "return");
            Check(bar.WasteTailMm == 0 || bar.WasteTailMm < job.MinimumReturnMm, "scrap");
        }
        foreach (var demand in job.Demands)
        {
            int shortfall = plan.Unfilled.SingleOrDefault(u => u.DemandId == demand.Id)?.Quantity ?? 0;
            Equal(demand.Quantity, pieces.Count(p => p.Id == demand.Id) + shortfall, "total demand");
        }
    }

    private static void Determinism()
    {
        var job = Job([Part("b", 30), Part("a", 30)], [Bar("B", 64), Bar("A", 64)], 2);
        var original = Solve(job);
        var reversed = Solve(job with { Stock = job.Stock.Reverse().ToArray(), Demands = job.Demands.Reverse().ToArray() });
        Equal("A", original.Bars.Single().Stock.Id, "deterministic tie");
        Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(reversed), "order independence");
    }

    private static void Returns()
    {
        // 100 = (3 + 2) + 60 + 5 + 30.
        var job = Job([Part("p", 60)], [Bar("s", 100) with { StartTrimMm = 3, EndTrimMm = 2 }], 5, 30,
            CuttingObjective.IrrecoverableWaste);
        var reusable = Solve(job);
        Equal(30m, reusable.Bars.Single().ReusableMm, "threshold inclusive");
        Equal(10m, reusable.ObjectiveValue, "gross faces + kerf only");
        var scrap = Solve(job with { MinimumReturnMm = 30.0001m });
        Equal(30m, scrap.Bars.Single().WasteTailMm, "under threshold");
        Equal(40m, scrap.ObjectiveValue, "include scrap");
        Equal(3, scrap.Totals!.CutCount, "gross faces + kerf");
        VerifyMap(job, reusable);
    }

    private static void Remnant()
    {
        var job = Job([Part("p", 50, 2)],
            [Bar("rem", 50, price: 2.45m) with { Origin = StockOrigin.Remnant }, Bar("new", 50, 2, 5.1m)]);
        var result = Solve(job);
        Equal(50m, result.ObjectiveValue, "only newly purchased length");
        Equal(100m, result.Totals!.StockMm, "both incoming bars");
        Equal(7.55m, result.Totals.Cost, "include handling price on remnant");
        Equal(1, result.Totals.PurchasedBars, "one purchased bar");
        VerifyMap(job, result);
    }

    private static void Precision()
    {
        var tight = Job([Part("p", 0.1m, 2)], [Bar("s", 0.3m)], 0.1m);
        Equal(0.1m, Solve(tight).Bars.Single().KerfLossMm, "no float drift");
        var precise = Job([Part("p", 1.000000000000000000000000001m)], [Bar("s", 1)]);
        Equal(CuttingStatus.Infeasible, Solve(precise).Status, "no implicit rounding");
        var infiniteCost = Job([Part("p", 1, 2)], [Bar("s", 1, 2, decimal.MaxValue)]);
        var large = Job([Part("p", 1, 2)], [Bar("s", decimal.MaxValue, 2)]);
        var unsafeMix = Job([Part("p", 1.000000000000000000000000001m)], [Bar("s", 9000)]);
        foreach (var invalid in new[]
        {
            infiniteCost, large, unsafeMix, Job([Part("p", 1, int.MaxValue)], [Bar("s", 1, int.MaxValue)]),
            Job([Part("p", 1)], [Bar("s", 1) with { StartTrimMm = decimal.MaxValue, EndTrimMm = decimal.MaxValue }])
        })
        {
            var answer = Solve(invalid);
            Equal(CuttingStatus.InvalidInput, answer.Status, "preflight range check");
            Check(answer.Diagnostics.Count != 0, "don't wrap or silently round");
        }
        Equal(CuttingStatus.Optimal, Solve(Job([Part("p", 1)], [Bar("s", 1, int.MaxValue)])).Status,
            "do not expand available stock");
    }

    private static void Limits()
    {
        // Best-fit decreasing: 6+3, 5+2+2; one 2 is left over. Exact: 6+2+2, 5+3+2.
        var job = Job([Part("a", 6), Part("b", 5), Part("c", 3), Part("d", 2, 3)], [Bar("x", 10, 2)]);
        var incomplete = Solve(job with { NodeLimit = 0 });
        Equal(CuttingStatus.Indeterminate, incomplete.Status, "failed heuristic isn't proof");
        Equal(CuttingStop.NodeLimit, incomplete.Stop, "explicit cutoff");
        Check(incomplete.ObjectiveValue is null && incomplete.Unfilled.Count > 0, "no complete quote");
        var optimal = Solve(job);
        Equal(CuttingStatus.Optimal, optimal.Status, "recover by exhaustive search");
        Equal(20m, optimal.ObjectiveValue, "exact");
        VerifyMap(job, optimal);
        var complete = Solve(job with { NodeLimit = 0, Stock = [Bar("x", 10, 3)] });
        Equal(CuttingStatus.Feasible, complete.Status, "feasible, no claim of proof");
        Equal(30m, complete.ObjectiveValue, "heuristic objective");
        var limited = Solve(job with { NodeLimit = 1 });
        Equal(CuttingStatus.Indeterminate, limited.Status, "no proof at cutoff");
        Equal(1L, limited.NodesVisited, "honor budget");
    }

    private static void Large()
    {
        var order = Job([Part("p", 100, 10000)], [Bar("s", 1000, 1000)]);
        var result = Solve(order);
        Equal(CuttingStatus.Feasible, result.Status, "bounded stack, verified heuristic");
        Equal(0, result.Unfilled.Count, "full coverage");
        Equal(1000, result.Bars.Count, "1000 bars");
        Equal(1000000m, result.Totals!.ProductMm, "all pieces");
    }

    // Independent control values: docs/TEST_STRATEGY.md, CUT-1 through CUT-4.
    private static void ReferenceBalance()
    {
        var job = Job([Part("a", 40), Part("b", 56)],
            [Bar("S", 102) with { StartTrimMm = 2, EndTrimMm = 2 }], 2);
        var answer = Solve(job);
        Equal(CuttingStatus.Optimal, answer.Status, "CUT-1 exact stock");
        Equal(1, answer.Bars.Single().SeparationCuts, "CUT-1 one separator");
        Equal(2m, answer.Totals!.KerfLossMm, "CUT-1 saw");
        Equal(1, answer.Totals.SeparationCuts, "CUT-1 shop separators");
        Equal(2, answer.Totals.FacingCuts, "CUT-1 facing operations");
        Equal(2, answer.Bars.Single().FacingCuts, "CUT-1 single bar faces");
        Equal(3, answer.Totals.CutCount, "CUT-1 all operations");
        Equal(4m, answer.Totals.TrimMm, "CUT-1 gross facing");
        var less = Solve(job with { Stock = [job.Stock[0] with { LengthMm = 101 }] });
        Equal(CuttingStatus.Infeasible, less.Status, "CUT-1 too short");
        foreach (var threshold in new[] { 5, 6, 7 })
        {
            var result = Solve(job with
            {
                Stock = [job.Stock[0] with { LengthMm = 110 }],
                MinimumReturnMm = threshold
            });
            Equal(2, result.Bars.Single().SeparationCuts, "CUT-1 with tail");
            Equal(4m, result.Totals!.KerfLossMm, "CUT-1 kerf");
            Equal(threshold <= 6 ? 6m : 0m, result.Totals.ReusableMm, "CUT-1 reusable");
            Equal(threshold <= 6 ? 0m : 6m, result.Totals.WasteTailMm, "CUT-1 scrap");
        }
    }

    private static void ReferenceObjectives()
    {
        var stock = new[] { Bar("S", 102, price: 9), Bar("T", 112, price: 5), Bar("R", 132, price: 13) }
            .Select(s => s with { StartTrimMm = 1, EndTrimMm = 1 }).ToArray();
        var job = Job([Part("d", 60), Part("e", 35)], stock, 2, 20);
        foreach (var (goal, id, value, loss, back) in new[]
        {
            (CuttingObjective.PurchasedLength, "S", 102m, 7m, 0m),
            (CuttingObjective.Cost, "T", 5m, 17m, 0m),
            (CuttingObjective.IrrecoverableWaste, "R", 6m, 6m, 31m)
        })
        {
            var plan = Solve(job with { Objective = goal });
            Equal(CuttingStatus.Optimal, plan.Status, "CUT-2 proof");
            Equal(id, plan.Bars.Single().Stock.Id, "CUT-2 bar");
            Equal(value, plan.ObjectiveValue, "CUT-2 value");
            Equal(loss, plan.Totals!.IrrecoverableWasteMm, "CUT-2 loss");
            Equal(back, plan.Totals.ReusableMm, "CUT-2 return");
            var duplicate = plan.Bars.Single().Stock with { Id = "parallel" };
            var tie = Solve(job with { Stock = [.. stock, duplicate], Objective = goal });
            Equal(value, tie.ObjectiveValue, "CUT-2 tied optimum");
        }
    }

    private static void ReferencePacking()
    {
        var job = Job([Part("a", 60), Part("b", 50), Part("c", 30), Part("d", 20, 3)], [Bar("S", 100, 3)]);
        Equal(300m, Solve(job with { NodeLimit = 0 }).ObjectiveValue, "CUT-3 heuristic");
        Equal(200m, Solve(job).ObjectiveValue, "CUT-3 optimum");
        Equal(CuttingStatus.Infeasible, Solve(job with { Stock = [Bar("S", 100)] }).Status, "CUT-3 one rod");
    }

    private static void ReferenceDecimals()
    {
        var job = Job(
            [Part("a", 0.60m, 2), Part("b", 0.35m, 2), Part("c", 0.25m, 2), Part("d", 0.15m, 2)],
            [Bar("s", 1.02m, 2, 9.01m) with { StartTrimMm = 0.01m, EndTrimMm = 0.01m },
                Bar("t", 1.12m, price: 5.02m), Bar("r", 1.32m, price: 13.03m) with { Origin = StockOrigin.Remnant }],
            0.02m, 0.20m);
        var expected = ExhaustiveOracle.Minimum(job)!;
        foreach (var goal in Enum.GetValues<CuttingObjective>())
        {
            var answer = Solve(job with { Objective = goal });
            Equal(CuttingStatus.Optimal, answer.Status, "CUT-4 proof");
            Equal(expected[goal], answer.ObjectiveValue, "CUT-4 exact amount");
            VerifyMap(job, answer);
            foreach (var bar in answer.Bars)
            {
                static int Centi(decimal length) => decimal.ToInt32(100m * length);
                int parts = bar.Pieces.Sum(x => Centi(x.LengthMm));
                int trim = Centi(bar.Stock.StartTrimMm) + Centi(bar.Stock.EndTrimMm);
                int loss = 2 * bar.SeparationCuts + Centi(bar.WasteTailMm);
                Equal(Centi(bar.Stock.LengthMm), parts + trim + loss + Centi(bar.ReusableMm), "CUT-4 grid");
            }
        }
    }

    private static void MissingInternalKerf()
    {
        // 2 × 50 without faces leaves 1 mm. A 3 mm separator cannot fit.
        var result = Solve(Job([Part("a", 50, 2)], [Bar("s", 101)], 3));
        Equal(CuttingStatus.Infeasible, result.Status, "one missing internal separator");
        Check(result.Diagnostics.Any(x => x.Code == "CUT_KERF"), "explain separator shortage");
    }

    private static void CapacityProof()
    {
        var job = Job([Part("d", 20, 100)], [Bar("S", 100, 19)]);
        Equal(CuttingStatus.Infeasible, Solve(job).Status, "less input length than demand");
        var excessive = job with { Stock = [Bar("S", 19, 10000)] };
        Equal(CuttingStatus.Infeasible, Solve(excessive).Status, "single blank too long");
        var noSpace = job with { Stock = [Bar("S", 21, 10000)], KerfMm = 2 };
        Equal(CuttingStatus.Infeasible, Solve(noSpace).Status, "single blank leaves forbidden sliver");
    }

    private static void LargeWaste()
    {
        // Purchase length and cost favor the 61 mm rod, but each 60 mm blank leaves
        // 1 mm of scrap. A 100 mm rod leaves a reusable tail, losing no material.
        var job = Job([Part("a", 60, 200)],
            [Bar("short", 61, 200, 1), Bar("long", 100, 200, 9)], 0, 30,
            CuttingObjective.IrrecoverableWaste);
        var answer = Solve(job);
        Equal(CuttingStatus.Feasible, answer.Status, "heuristic");
        Equal(0m, answer.ObjectiveValue, "prioritize scrap, not unit price");
    }

    private static void SharedBudget()
    {
        var other = MildSteel with { Condition = "нормализованный" };
        var request = Job([Part("p", 60), Part("q", 40) with { Key = other }],
            [Bar("a", 70), Bar("b", 50) with { Key = other }]) with { NodeLimit = 1 };
        var result = Solve(request);
        Equal(1L, result.NodesVisited, "global limit");
        Equal(CuttingStatus.Feasible, result.Status, "one group unfinished");
        Equal(CuttingStop.NodeLimit, result.Stop, "group budget");
        Equal(120m, result.ObjectiveValue, "sum both materials");
    }

    private static void Cancellation()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        try
        {
            CuttingStockSolver.Solve(Job([Part("x", 1)], [Bar("a", 1)]), source.Token);
            throw new InvalidOperationException("cancellation ignored");
        }
        catch (OperationCanceledException ex) when (ex.CancellationToken == source.Token) { }
    }
}
