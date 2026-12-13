using BendCalc.Desktop.Presentation;
using BendCalc.Optimization;

internal static partial class Program
{
    static async Task CutChecks()
    {
        var w = new Workspace();
        var c = w.Cutting;
        Check(c.Demands.Count == 0 && c.Stock.Count == 0 && c.Result == null, "A default draft must not invent demand");
        c.LoadExample();
        await c.CalculateAsync();
        Check(c.Result?.Status == CuttingStatus.Optimal, "Example not proved optimal");
        Check(c.Result?.Bars.Single().Stock.Id == "S" && c.Result.ObjectiveValue == 102, "Purchased-length objective");
        c.Objective = "Cost";
        Check(c.Result == null && c.Bars.Count == 0, "Objective change left a stale map");
        await c.CalculateAsync();
        Check(c.Result?.Bars.Single().Stock.Id == "T" && c.Result.ObjectiveValue == 5, "Cost objective");
        c.Objective = "IrrecoverableWaste";
        await c.CalculateAsync();
        Check(c.Result?.Bars.Single().Stock.Id == "R" && c.Result.ObjectiveValue == 6, "Loss objective");
        Check(c.Result?.Totals?.FacingCuts == 2 && c.Result.Totals.SeparationCuts == 2 &&
            c.Result.Totals.ReusableMm == 31, "Facing or scrap lost");
        c.Demands[0].Length = "60,0";
        Check(!c.Demands[0].Confirmed && c.Result == null, "Manual length change retains approval");
        await c.CalculateAsync();
        Check(c.Result?.Status == CuttingStatus.InvalidInput && c.Result.Diagnostics.Any(d => d.Code == "CUT_STATE"),
            "Partial row sent without an explicit complete length");
        c.Demands[0].Confirmed = true;
        c.Demands[1].Profile = "проволока";
        await c.CalculateAsync();
        Check(c.Result?.Status == CuttingStatus.Infeasible && c.Result.ObjectiveValue == null
              && c.Result.Unfilled.Count == 1, "Incompatible stock incorrectly applied");
        c.Demands[1].Profile = c.Demands[0].Profile;
        c.Demands[0].Quantity = "2,5";
        await c.CalculateAsync();
        Check(c.Result == null && c.Issues.Count > 0, "Fractional quantity accepted");
        c.Demands[0].Quantity = "1";
        c.Kerf = "1,00000000000000000000000000001";
        await c.CalculateAsync();
        Check(c.Result == null && c.Issues.Count > 0, "Decimal precision was silently lost");
        c.Kerf = "2.0";
        c.Threshold = "31,0";
        await c.CalculateAsync();
        Check(c.Result?.Totals?.ReusableMm == 31, "Inclusive threshold with RU decimal");
        c.Clear();
        c.Kerf = "0"; c.Threshold = "10";
        foreach (var (id, length, quantity) in new[] { ("a","6","1"), ("b","5","1"), ("c","3","1"), ("d","2","3") })
        {
            c.AddDemand();
            var row = c.Demands[^1];
            row.Id = id; row.Material = "Ст3"; row.Condition = "ГК"; row.Profile = "12";
            row.Length = length; row.Quantity = quantity; row.Confirmed = true;
        }
        c.AddStock();
        var stock = c.Stock.Single();
        stock.Id = "x"; stock.Material = "Ст3"; stock.Condition = "ГК"; stock.Profile = "12";
        stock.Quantity = "2"; stock.Length = "10"; stock.Price = "10,5"; stock.Start = "0"; stock.End = "0";
        c.NodeLimit = "0";
        await c.CalculateAsync();
        Check(c.Result?.Status == CuttingStatus.Indeterminate && c.Result.ObjectiveValue == null,
            "Limited search incorrectly claimed impossibility");
        stock.Quantity = "3";
        await c.CalculateAsync();
        Check(c.Result?.Status == CuttingStatus.Feasible && c.Result.ObjectiveValue == 30, "Heuristic claim");
        c.NodeLimit = "250000";
        await c.CalculateAsync();
        Check(c.Result?.Status == CuttingStatus.Optimal && c.Result.ObjectiveValue == 20, "Exact optimum");
        c.Stock[0].Remnant = true;
        await c.CalculateAsync();
        Check(c.Result?.Totals?.PurchasedMm == 0 && c.Result.Totals.Cost == 21, "Remnant cost applied as purchase");
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        await c.CalculateAsync(aborted.Token);
        Check(!c.IsRunning && c.Result == null && c.Status.Contains("отмен", StringComparison.OrdinalIgnoreCase),
            "Aborted search published stale data");
        var dir = Directory.CreateTempSubdirectory("BendCalc-Cut-");
        try
        {
            var p = Path.Combine(dir.FullName, "карта.bcproj");
            c.Kerf = "3,";
            w.SaveAs(p);
            var other = new Workspace();
            other.Open(p);
            var again = other.Cutting;
            Check(again.Kerf == "3," && again.Stock[0].Remnant && again.Stock[0].Price == "10,5"
                && again.Demands[3].Quantity == "3" && again.Result == null, "Cutting draft save/open failed");
            again.RemoveDemand(1);
            Check(again.Demands.Count == 3, "Row deletion");
            other.Undo();
            Check(again.Demands.Count == 4 && again.Demands[1].Id == "b", "Undo row deletion");
            other.Redo();
            Check(again.Demands.Count == 3, "Redo row deletion");
        }
        finally { dir.Delete(recursive: true); }
    }
}
