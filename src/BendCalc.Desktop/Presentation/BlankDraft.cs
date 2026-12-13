using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using BendCalc.Calculations;

namespace BendCalc.Desktop.Presentation;

internal sealed record AllowanceInput(string Id = "", string Purpose = "", string Length = "", string Basis = "", string Operation = "");

internal sealed record BlankDraft(string Version, ImmutableArray<AllowanceInput> Rows, string Material,
    DensityRecord? Published, ImmutableDictionary<string, string> Custom, MassSection? LinearSection,
    bool UseCorrection, ImmutableDictionary<string, string> Correction, string? ConfirmedScope, bool Tube, string Wall)
{
    private static ImmutableDictionary<string, string> EmptyFields(params string[] names) =>
        names.ToImmutableDictionary(x => x, _ => "");
    public static BlankDraft Empty { get; } = new(BlankCalculator.Method.Version, [], "none", null,
        EmptyFields("id", "name", "state", "value", "linear", "source", "version", "comment"), null,
        false, EmptyFields("delta", "basis", "operation", "code", "version", "source", "author", "date"),
        null, false, "");

    public void Validate()
    {
        static bool Ok(string? text, int limit) => text != null && text.Length <= limit && !text.Any(char.IsControl);
        static bool ValidFields(ImmutableDictionary<string, string> actual, ImmutableDictionary<string, string> expected) =>
            actual.Count == expected.Count && expected.Keys.All(k => actual.TryGetValue(k, out var val) && Ok(val, 500));
        if (Version != Empty.Version || Rows.IsDefault || Rows.Length > BlankCalculator.MaximumAllowances ||
            !ValidFields(Custom, Empty.Custom) || !ValidFields(Correction, Empty.Correction) || !Ok(Wall, 64) ||
            (ConfirmedScope != null && !Ok(ConfirmedScope, 64)) || !Ok(Material, 100))
            throw new FormatException("Некорректная структура расчёта заготовки.");
        if (Published != null)
        {
            if (Material != Published.Id || Published.Kind != MaterialDataKind.Published ||
                !Ok(Published.Designation, 500) || !Ok(Published.Source, 1000) || !Ok(Published.State, 500) ||
                !Ok(Published.Comment, 500) || !Ok(Published.Version, 100) || !double.IsFinite(Published.DensityKgPerM3))
                throw new FormatException("Неверный снимок справочника.");
        }
        else if (Material is not ("none" or "density" or "linear"))
            throw new FormatException("Нет снимка материала.");
        foreach (var row in Rows)
            if (row == null || !Ok(row.Id, 256) || !Ok(row.Length, 64) || !Ok(row.Purpose, 256) ||
                !Ok(row.Basis, 256) || !Ok(row.Operation, 256)) throw new FormatException("Некорректный припуск.");
    }
}

public sealed class AllowanceRow : Observable
{
    private AllowanceInput row;
    private readonly Action<AllowanceInput> change;
    internal AllowanceRow(AllowanceInput input, Action<AllowanceInput> onEdit) { row = input; change = onEdit; }
    private void Edit(AllowanceInput next, [CallerMemberName] string key = "")
    {
        if (row == next) return;
        row = next;
        change(next);
        Changed(key);
    }
    public string Id { get => row.Id; set => Edit(row with { Id = value ?? "" }); }
    public string Purpose { get => row.Purpose; set => Edit(row with { Purpose = value ?? "" }); }
    public string Length { get => row.Length; set => Edit(row with { Length = value ?? "" }); }
    public string Basis { get => row.Basis; set => Edit(row with { Basis = value ?? "" }); }
    public string Operation { get => row.Operation; set => Edit(row with { Operation = value ?? "" }); }
}
