using System.Numerics;

namespace BendCalc.Optimization;

internal static class CuttingValidation
{
    internal sealed record Input(CutDemand[] Demands, StockItem[] Stock, List<CuttingDiagnostic> Issues);

    public static Input Read(CuttingRequest job, CancellationToken token)
    {
        var issues = new List<CuttingDiagnostic>();
        void Reject(string code, string message) => issues.Add(new(code, message, CuttingScope.Request));

        if (job.Demands is not { Count: > 0 and <= CuttingStockSolver.MaxRows } ||
            job.Stock is not { Count: <= CuttingStockSolver.MaxRows })
        {
            Reject("CUT_SIZE", $"Требуется хотя бы одна потребность. В каждой таблице до {CuttingStockSolver.MaxRows} строк.");
            return new([], [], issues);
        }

        if (!Enum.IsDefined(job.Objective))
            Reject("CUT_OBJECTIVE", "Не указана допустимая цель раскроя.");
        if (job.Currency is not { Length: 3 } || !job.Currency.All(c => c is >= 'A' and <= 'Z'))
            Reject("CUT_CURRENCY", "Задайте единый трёхбуквенный код валюты, например RUB.");
        if (job.KerfMm < 0 || job.MinimumReturnMm < 0)
            Reject("CUT_RULE", "Ширина пропила и минимальный годный остаток не могут быть отрицательными.");
        if (job.NodeLimit < 0)
            Reject("CUT_LIMIT", "Лимит поиска не может быть отрицательным.");

        // Do not enumerate an unbounded number of copies of the physical stock.
        var demand = job.Demands.ToArray();
        var stock = job.Stock.ToArray();
        var demandIds = Duplicates(demand.Select(x => x?.Id));
        var stockIds = Duplicates(stock.Select(x => x?.Id));
        var valid = new List<CutDemand>(demand.Length);
        var lengths = new ExactRange();
        var prices = new ExactRange();
        lengths.Include(job.KerfMm);
        long pieces = 0;
        for (int i = 0; i < demand.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = demand[i];
            void Error(string code, string message) =>
                issues.Add(new(code, message, CuttingScope.Demand, row?.Id, i));
            if (row is null)
            {
                Error("CUT_ROW", "Отсутствует строка потребности.");
                continue;
            }

            int before = issues.Count;
            if (!ValidText(row.Id) || demandIds.Contains(row.Id))
                Error("CUT_ID", "Нужен уникальный идентификатор исполнения.");
            if (!ValidKey(row.Key))
                Error("CUT_KEY", "Укажите материал, состояние и сортамент заготовки.");
            if (row.State is not (BlankState.Geometric or BlankState.Profiled))
                Error("CUT_STATE", "Нужен полный актуальный расчёт заготовки, не частичный или архивный результат.");
            if (row.Quantity < 1 || row.Quantity > CuttingStockSolver.MaxPieces)
                Error("CUT_QUANTITY", $"Количество заготовок должно быть от 1 до {CuttingStockSolver.MaxPieces}.");
            if (row.LengthMm <= 0)
                Error("CUT_LENGTH", "Длина заготовки должна быть положительной.");
            if (issues.Count != before)
                continue;

            valid.Add(row);
            pieces += row.Quantity;
            lengths.Include(row.LengthMm);
        }

        for (int i = 0; i < stock.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = stock[i];
            void Error(string code, string message) =>
                issues.Add(new(code, message, CuttingScope.Stock, row?.Id, i));
            if (row is null)
            {
                Error("CUT_ROW", "Отсутствует строка склада.");
                continue;
            }
            if (!ValidText(row.Id) || stockIds.Contains(row.Id))
                Error("CUT_ID", "Нужен уникальный идентификатор складской позиции.");
            if (!ValidKey(row.Key))
                Error("CUT_KEY", "Укажите материал, состояние и сортамент хлыста.");
            if (row.Quantity < 0 || row.CostPerBar < 0 || !Enum.IsDefined(row.Origin))
                Error("CUT_STOCK", "Укажите источник, неотрицательное количество и цену за хлыст.");
            if (row.LengthMm <= 0 || row.StartTrimMm < 0 || row.EndTrimMm < 0 ||
                row.StartTrimMm >= row.LengthMm || row.EndTrimMm >= row.LengthMm - row.StartTrimMm)
                Error("CUT_TRIM", "Торцовки должны быть неотрицательны, после них должна оставаться положительная длина.");

            lengths.Include(row.LengthMm);
            lengths.Include(row.StartTrimMm);
            lengths.Include(row.EndTrimMm);
            prices.Include(row.CostPerBar);
        }

        if (pieces > CuttingStockSolver.MaxPieces)
            Reject("CUT_SIZE", $"Задание содержит больше {CuttingStockSolver.MaxPieces} заготовок.");
        if (!lengths.IsExact(pieces) || !prices.IsExact(pieces))
            Reject("CUT_PRECISION", "Сочетание точности, размера и количества не гарантирует точных сумм. Проверьте единицы и разрядность входных данных.");

        return new(valid.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray(), stock, issues);
    }

    private static HashSet<string> Duplicates(IEnumerable<string?> ids)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? id in ids)
            if (id != null && !seen.Add(id))
                duplicates.Add(id);
        return duplicates;
    }

    private static bool ValidKey(StockKey? key) => key is not null &&
        ValidText(key.Material) && ValidText(key.Condition) && ValidText(key.Profile);

    private static bool ValidText(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256;

    // Decimal can silently lose its least significant digits when aligning widely different
    // scales, even in checked arithmetic. Bound the largest possible sum in shared base-10
    // units with arbitrary precision first. Every used bar supplies at least one part, so
    // the number of bars and of part-separation cuts is bounded by the requested quantity.
    private sealed class ExactRange
    {
        private static readonly BigInteger MaxCoefficient = (BigInteger.One << 96) - 1;
        private int scale;
        private BigInteger maximum;

        internal void Include(decimal value)
        {
            if (value <= 0)
                return;
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(value, bits);
            var coefficient = ((BigInteger)(uint)bits[2] << 64) |
                              ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
            int places = value.Scale;
            while (places > 0 && coefficient % 10 == 0)
            {
                coefficient /= 10;
                places--;
            }
            if (places > scale)
            {
                maximum *= BigInteger.Pow(10, places - scale);
                scale = places;
            }
            maximum = BigInteger.Max(maximum, coefficient * BigInteger.Pow(10, scale - places));
        }

        internal bool IsExact(long count) => maximum * count <= MaxCoefficient;
    }
}
