using BendCalc.Optimization;

namespace BendCalc.Optimization.UnitTests;

/// <summary>
/// TEST-15-03: enumerate all functions from individual parts to numbered physical bars
/// with a mixed-radix counter. No production placement, comparison or trimming helpers.
/// Evaluate each completed assignment at once, never using a partial-plan bound.
/// Only for the small synthetic fixtures in this suite.
/// </summary>
internal static class ExhaustiveOracle
{
    internal static Dictionary<CuttingObjective, decimal>? Minimum(CuttingRequest job)
    {
        var parts = job.Demands.SelectMany(x => Enumerable.Repeat(x, x.Quantity)).ToArray();
        var bars = job.Stock.SelectMany(x => Enumerable.Repeat(x, x.Quantity)).ToArray();
        int count = 1;
        for (int i = 0; i < parts.Length; i++)
            count = checked(count * bars.Length);

        decimal minPurchase = decimal.MaxValue, minPrice = decimal.MaxValue, minLoss = decimal.MaxValue;
        int[] multiplicity = new int[bars.Length];
        decimal[] orderedLengths = new decimal[bars.Length];
        for (int assignment = 0; assignment < count; assignment++)
        {
            Array.Clear(multiplicity);
            Array.Clear(orderedLengths);
            int code = assignment;
            bool ok = true;
            foreach (var part in parts)
            {
                int index = code % bars.Length;
                code /= bars.Length;
                if (bars[index].Key != part.Key)
                {
                    ok = false;
                    break;
                }
                multiplicity[index]++;
                orderedLengths[index] += part.LengthMm;
            }

            decimal purchase = 0, price = 0, loss = 0;
            for (int b = 0; b < bars.Length && ok; b++)
            {
                if (multiplicity[b] == 0)
                    continue;
                var bar = bars[b];
                decimal faces = bar.StartTrimMm + bar.EndTrimMm;
                decimal separators = (multiplicity[b] - 1) * job.KerfMm;
                decimal excess = bar.LengthMm - orderedLengths[b] - faces - separators;
                if (excess < 0 || (excess > 0 && excess < job.KerfMm))
                {
                    ok = false;
                    break;
                }
                decimal tail = excess == 0 ? 0 : excess - job.KerfMm;
                decimal returnable = tail >= job.MinimumReturnMm ? tail : 0;
                loss += bar.LengthMm - orderedLengths[b] - returnable;
                price += bar.CostPerBar;
                if (bar.Origin == StockOrigin.Purchase)
                    purchase += bar.LengthMm;
            }
            if (!ok)
                continue;
            minPurchase = Math.Min(minPurchase, purchase);
            minPrice = Math.Min(minPrice, price);
            minLoss = Math.Min(minLoss, loss);
        }
        return minPurchase == decimal.MaxValue ? null : new()
        {
            [CuttingObjective.PurchasedLength] = minPurchase,
            [CuttingObjective.Cost] = minPrice,
            [CuttingObjective.IrrecoverableWaste] = minLoss
        };
    }
}
