using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BendCalc.Calculations;
using BendCalc.Optimization;

namespace BendCalc.Desktop.Presentation;

internal sealed record BatchCutSource(Guid Uid, string Fingerprint);

/// <summary>
/// Prepared only for a valid finished blank. Snapshot equality—not selection, table position or
/// displayed digits—governs whether a managed demand still corresponds to its source.
/// </summary>
internal sealed record BatchCutCandidate(CutInput? Item, string Issue)
{
    private static string Digest(object data) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
    private static bool Key(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 256 && !value.Any(char.IsControl);

    internal static string Identity(BatchRow row)
    {
        string code = row.Designation.Trim();
        string variant = row.Number.Trim();
        return code == "" || variant == "" ? code : code + " / " + variant;
    }

    internal static string StockMaterial(BlankResult result)
    {
        string name = (result.Density?.Designation ?? result.LinearWeight?.Designation ?? "").Trim();
        string id = (result.Density?.Id ?? result.LinearWeight?.Id ?? "").Trim();
        // Distinguish a literal bracket in the designation from the record separator.
        static string Encode(string value) => value.Replace(@"\", @"\\").Replace("[", @"\[").Replace("]", @"\]");
        return name == "" || id == "" ? "" : $"{Encode(name)} [{Encode(id)}]";
    }

    internal static BatchCutCandidate Read(BatchRow row, BatchPattern pattern)
    {
        string id = Identity(row);
        if (!Key(id)) return new(null, "Укажите обозначение. Вместе с исполнением не более 256 знаков в одну строку.");
        if (!int.TryParse(row.Quantity.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int quantity)
            || quantity is < 1 or > CuttingStockSolver.MaxPieces)
            return new(null, $"Требуется целое количество 1…{CuttingStockSolver.MaxPieces}.");
        if (!row.IsValid || row.Drawing.Model is not { IsPartial: false } ||
            row.Blank is not { BlankLengthMm: double length, GeometricLengthMm: double axis,
                AllowanceTotalMm: double allowances, Status: CalculationStatus.Geometric or CalculationStatus.Profiled } b)
            return new(null, "Нет действительной полной заготовки. Сверьте диагностику строки.");
        string raw = Numbers.Raw(length);
        if (CutParser.Exact(raw) is not > 0m)
            return new(null, "Длина не представима точно для раскроя. Уточните производственный размер отдельно.");
        if (!Key(row.SectionDescription)) return new(null, "Не определён сортамент.");
        string material = "", condition = "";
        if (pattern.Blank.Material != "none")
        {
            material = StockMaterial(b);
            condition = (b.Density?.State ?? b.LinearWeight?.State ?? "").Trim();
            if (b.MassBasis == MassBasis.Unavailable || !Key(material) || !Key(condition) ||
                (b.Density?.Kind ?? b.LinearWeight?.Kind) is not (MaterialDataKind.Published or MaterialDataKind.User))
                return new(null, "Проверьте материал, его состояние, размер и область источника. Длина доступна отдельно.");
        }

        var shape = pattern.Shape;
        var source = new BatchCutSource(row.Uid, Digest(new
        {
            schema = 1, row.Uid, row.Designation, row.Number, quantity, shape.Id, shape.Version, shape.Basis,
            shape.Variant, shape.Mirror, shape.Reverse, shape.Section, row.SectionDescription,
            // Order is explicit: dictionary enumeration can differ across processes after reopening.
            fields = row.Resolved.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
                new { p.Key, p.Value, raw = row.Item.Overrides.GetValueOrDefault(p.Key) ?? pattern.Common[p.Key] }),
            b.Allowances, b.Correction, b.Density, b.LinearWeight, b.MassBasis, pattern.Blank.Material
        }));
        var origin = new BlankOrigin(b.Method.Id, b.Method.Version, $"{shape.Id} · {shape.Version}", b.Status,
            axis, b.TechnicalCorrectionMm, allowances, length, source);
        return new(new(id, material, condition, row.SectionDescription, raw,
            quantity.ToString(CultureInfo.InvariantCulture), true, Origin: origin), "");
    }

    internal BatchCutCandidate WithManualKey(string material, string condition)
    {
        if (Item == null || Item.Material != "") return this;
        string m = material.Trim(), c = condition.Trim();
        if (!Key(m) || !Key(c)) return new(null, "Введите материал и состояние для переноса.");
        var origin = Item.Origin!;
        var source = origin.Batch!;
        return new(Item with
        {
            Material = m, Condition = c,
            Origin = origin with { Batch = source with { Fingerprint = Digest(new { source.Fingerprint, m, c }) } }
        }, "");
    }
}

public sealed record BatchTransferLine(int Position, string Id, string Status, string Length, string Quantity,
    string Material, string Condition, string Profile, string Action, bool IsSkipped);

/// <summary>Read-only plan plus explicit approval. Applying a plan is one undoable job change.</summary>
public sealed class BatchCutTransfer : Observable
{
    private readonly BatchWorkspace table;
    private readonly CuttingWorkspace job;
    private readonly Func<bool> unchanged;
    private readonly ImmutableArray<BatchRow> selected;
    private readonly CutDraft original;
    private CutDraft? next;
    private string material = "", condition = "";
    private bool confirmed, applied;
    public int Hidden { get; }
    public int Added { get; private set; }
    public int Updated { get; private set; }
    public int Skipped { get; private set; }
    public int Unchanged { get; private set; }
    public string Problem { get; private set; } = "";
    public IReadOnlyList<BatchTransferLine> Rows { get; private set; } = [];
    public bool NeedsMaterial { get; }
    public string Material { get => material; set { if (value != null && material != value) { material = value; Build(); } } }
    public string Condition { get => condition; set { if (value != null && condition != value) { condition = value; Build(); } } }
    public string Summary => $"Видимых отмеченных: {Rows.Count}. Скрытых, вне переноса: {Hidden}. " +
        $"Добавить: {Added}. Обновить: {Updated}. Без изменений: {Unchanged}. Пропустить: {Skipped}.";
    public bool CanConfirm => next != null && !applied;
    public bool Confirmed
    {
        get => confirmed;
        set { confirmed = value && CanConfirm; Changed(); Changed(nameof(CanApply)); }
    }
    public bool CanApply => CanConfirm && Confirmed;

    internal BatchCutTransfer(BatchWorkspace batch, CuttingWorkspace cutting, CutDraft snapshot, Func<bool> isCurrent)
    {
        table = batch; job = cutting; unchanged = isCurrent; original = snapshot;
        selected = batch.Visible.Where(r => r.Checked).ToImmutableArray();
        Hidden = batch.HiddenChecked;
        NeedsMaterial = batch.Pattern.Blank.Material == "none";
        Build();
    }

    private bool Current() => unchanged() && !applied && Hidden == table.HiddenChecked &&
        selected.SequenceEqual(table.Visible.Where(r => r.Checked));
    private const string Stale = "Состав ведомости, отметки или заказ изменились. Откройте перенос заново.";

    private void Build()
    {
        next = null;
        confirmed = false;
        Added = Updated = Unchanged = Skipped = 0;
        if (!Current())
        {
            Problem = Stale; Rows = []; Changed(string.Empty); return;
        }

        var demands = original.Demands.ToBuilder();
        var existing = new Dictionary<Guid, int>();
        var ids = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < demands.Count; i++)
        {
            if (demands[i].Origin?.Batch is { } source) existing.Add(source.Uid, i);
            string id = demands[i].Id.Trim();
            if (!ids.TryGetValue(id, out var positions)) ids.Add(id, positions = []);
            positions.Add(i);
        }
        var repeats = selected.Select(BatchCutCandidate.Identity).GroupBy(id => id, StringComparer.Ordinal)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var lines = new List<BatchTransferLine>(selected.Length);
        foreach (var row in selected)
        {
            var candidate = row.CutCandidate.WithManualKey(material, condition);
            var item = candidate.Item;
            var key = BatchCutCandidate.Identity(row);
            bool found = existing.TryGetValue(row.Uid, out int old);
            string reason = candidate.Issue;
            if (reason == "" && repeats.Contains(key)) reason = "Обозначение и исполнение повторяются среди отмеченных.";
            if (reason == "" && ids.TryGetValue(key, out var matches) && matches.Any(index => !found || index != old))
                reason = "Этот код уже занят другой строкой заказа.";

            string action;
            if (item == null || reason != "")
            {
                action = "Пропустить · " + reason;
                ++Skipped;
            }
            else if (!found)
            {
                demands.Add(item); action = "Добавить"; ++Added;
            }
            else if (demands[old] == item)
            {
                action = "Без изменений"; ++Unchanged;
            }
            else
            {
                var before = demands[old];
                action = $"Обновить · было: {before.Id}, {before.Quantity} шт. × {before.Length} мм, " +
                    $"{before.Material}, {before.Condition}, {before.Profile}.";
                demands[old] = item;
                ++Updated;
            }
            lines.Add(new(row.Position + 1, key, row.Status, item?.Length ?? "—", item?.Quantity ?? row.Quantity,
                item?.Material ?? "—", item?.Condition ?? "—", item?.Profile ?? "—", action, reason != ""));
        }
        Rows = lines.AsReadOnly();
        Problem = original.IsExample ? "Демонстрационный раскрой не смешивается с заказом. Начните новое задание." :
            selected.Length == 0 ? "Отметьте флажками видимые строки ведомости." :
            Added + Updated == 0 ? "Нет изменений для передачи." :
            demands.Count > CuttingStockSolver.MaxRows ? $"В заказе более {CuttingStockSolver.MaxRows} строк." : "";
        if (Problem == "")
        {
            long pieces = 0;
            foreach (var d in demands)
            {
                if (!int.TryParse(d.Quantity.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int qty) || qty < 1)
                {
                    Problem = "Исправьте количество в существующем заказе перед переносом."; break;
                }
                pieces += qty;
            }
            if (pieces > CuttingStockSolver.MaxPieces)
                Problem = $"С учётом текущего заказа более {CuttingStockSolver.MaxPieces} заготовок. Разделите задание.";
        }
        if (Problem == "") next = original with { Demands = demands.ToImmutable() };
        Changed(string.Empty);
    }

    public void Apply()
    {
        if (!Current()) throw new InvalidOperationException(Stale);
        if (!CanApply || next == null) throw new InvalidOperationException("Проверьте строки и подтвердите перенос.");
        next.Validate();
        job.ApplyTransfer(next);
        applied = true;
        confirmed = false;
        Changed(string.Empty);
    }
}

public sealed partial class Workspace
{
    public BatchCutTransfer PrepareBatchTransfer()
    {
        var baseline = state;
        return new(Batch, Cutting, baseline.Cut ?? CutDraft.Empty, () => ReferenceEquals(baseline, state));
    }
}
