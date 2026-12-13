using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

/// <summary>
/// One measured slice: one thickness, one inner radius, one direction and one kind of ordinate.
/// There is no interpolation across tools, materials, radii, directions or versions.
/// </summary>
internal sealed class SheetTableResolver
{
    // Per calculation, not a global cache. The same version may have many slices, but a
    // particular slice and the source identity must be unambiguous across the whole part.
    private readonly record struct Slice(ProfileReference Reference, BendConditions Conditions,
        double Thickness, double Radius, int Sign, SheetTableQuantity Quantity);
    private readonly record struct SignedKey(ProfileReference Reference, BendConditions Conditions,
        double Thickness, double Radius, double Turn);

    private readonly Dictionary<(string Id, string Version), ProfileReference> references = [];
    private readonly Dictionary<Slice, (InterpolationRule Rule, SheetTablePoint[] Rows)> slices = [];
    private readonly Dictionary<SignedKey, SheetRule> rules = [];

    internal CalculationDiagnostic? CheckRule(SheetRule rule)
    {
        var profile = rule.Profile;
        var key = (profile.Id, profile.Version);
        if (references.TryGetValue(key, out var recorded) && recorded != profile)
            return Scope(nameof(ProfileReference), "Различаются реквизиты или статус одной версии профиля.",
                "Восстановите исходную запись или укажите отдельную версию для изменённых данных.");
        references[key] = profile;
        // Direct parameters, measured rows (even unused) and interpolated results share a
        // single exact signed key. Distinct ordinates are not implicit conversions of evidence.
        var node = new SignedKey(profile, rule.Conditions, rule.ThicknessMm, rule.InsideRadiusMm, rule.TurnRad);
        if (rules.TryGetValue(node, out var previous) && previous != rule)
            return Scope(nameof(SheetRule), "В одной версии профиля для одинакового гиба заданы разные величины или значения.",
                "Согласуйте K, BA или BD с исходной записью либо явно выберите отдельный профиль или редакцию.");
        rules[node] = rule;
        return null;
    }

    internal CalculationDiagnostic? Resolve(SheetTableSelection selection, SheetFold fold,
        BendConditions conditions, double thickness, out SheetRule? rule, out SheetTableEvidence? evidence)
    {
        rule = null;
        evidence = null;
        if (selection.Profile is not { } table) return Missing(nameof(selection.Profile));
        if (CheckProfile(table.Reference) is { } sourceError) return sourceError;
        if (table.Reference.Id != selection.ProfileId || table.Reference.Version != selection.ProfileVersion)
            return Scope(nameof(selection.Profile), "Выбрана другая таблица или редакция.",
                "Восстановите исходную запись по точному идентификатору и версии.");
        if (CheckConditions(conditions, table.Conditions) is { } mismatch) return mismatch;
        if (table.ThicknessMm != thickness || table.InsideRadiusMm != fold.InsideRadiusMm)
            return Scope(nameof(selection.Profile), "Толщина или внутренний радиус отличаются от условий таблицы.",
                "Выберите данные для точных размеров без пересчёта между радиусами и толщинами.");
        if (table.Convention != AngleConvention.TurnRadians)
            return Basis(nameof(table.Convention), "Используйте знаковый поворот в радианах, не внутренний угол.");
        if (table.Quantity == SheetTableQuantity.Unspecified || !Enum.IsDefined(table.Quantity))
            return Scope(nameof(table.Quantity), "Не определена величина в таблице.",
                "Укажите ровно один вид данных: K, BA или BD.");
        if (!Enum.IsDefined(table.Interpolation))
            return Scope(nameof(table.Interpolation), "Неизвестный режим интерполяции.",
                "Выберите точное совпадение или явно разрешённую линейную интерполяцию.");
        if (table.Points.IsDefaultOrEmpty)
            return Scope(nameof(table.Points), "Нет измеренных узлов.", "Добавьте данные для одного направления гиба.");

        var target = fold.TurnRad;
        // Reuse the same applicability checks and K / BA / BD equations for every measured row,
        // including unused ones. Sort a copy only, leaving the recorded order in the evidence.
        var points = table.Points.ToArray();
        for (var i = 0; i < points.Length; i++)
        {
            var point = points[i];
            if (!ValidTurn(point.TurnRad)) return Angle($"Points[{i}].TurnRad");
            if (Math.Sign(point.TurnRad) != Math.Sign(target))
                return Scope($"Points[{i}].TurnRad", "Направление гиба не совпадает со знаками в таблице.",
                    "Не переносите измерения на зеркальную операцию.");
            var row = AsRule(table, point.TurnRad, point.Value);
            var test = SheetBend.CalculateZone(row, conditions, thickness, fold.InsideRadiusMm, point.TurnRad);
            if (test.Value is null)
            {
                var diagnostic = test.Diagnostics[0];
                return diagnostic with { Parameter = $"Points[{i}].{diagnostic.Parameter}" };
            }
            if (CheckRule(row) is { } conflict) return conflict with { Parameter = $"Points[{i}].Value" };
        }
        Array.Sort(points, static (a, b) => a.TurnRad.CompareTo(b.TurnRad));
        for (var i = 1; i < points.Length; i++)
            if (points[i - 1].TurnRad == points[i].TurnRad)
                return Scope(nameof(table.Points), "Один поворот задан несколькими узлами.",
                    "Задайте однозначное значение в каждом узле. Автоматическое усреднение не выполняется.");

        var slice = new Slice(table.Reference, conditions, thickness, fold.InsideRadiusMm, Math.Sign(target), table.Quantity);
        if (slices.TryGetValue(slice, out var previous) &&
            (previous.Rule != table.Interpolation || !previous.Rows.AsSpan().SequenceEqual(points)))
            return Scope(nameof(table.Points), "Одна версия таблицы содержит противоречивые узлы или правила.",
                "Выберите согласованные данные для этих условий или сохраните новую версию.");
        slices[slice] = (table.Interpolation, points);

        if (target < points[0].TurnRad || target > points[^1].TurnRad)
            return Scope(nameof(fold.TurnRad), "Поворот вне измеренного диапазона.",
                "Добавьте проверенные узлы. Экстраполяция запрещена.");

        var index = Array.FindIndex(points, p => p.TurnRad >= target);
        var upper = points[index];
        var lower = upper;
        var value = upper.Value;
        var interpolate = upper.TurnRad != target;
        if (interpolate)
        {
            if (table.Interpolation != InterpolationRule.PiecewiseLinear)
                return Scope(nameof(table.Interpolation), "Нет точного узла, а интерполяция не разрешена.",
                    "Выберите измеренный поворот или версию профиля с явной линейной интерполяцией.");
            lower = points[index - 1];
            if (lower.Value != upper.Value)
            {
                // Measure from the closer endpoint, avoiding a rounded 1 − fraction.
                var fromLower = target - lower.TurnRad <= upper.TurnRad - target;
                var near = fromLower ? lower : upper;
                var far = fromLower ? upper : lower;
                var fraction = (target - near.TurnRad) / (far.TurnRad - near.TurnRad);
                value = Math.FusedMultiplyAdd(fraction, far.Value - near.Value, near.Value);
                if (!(fraction is > 0 and < 1) ||
                    !(value > Math.Min(lower.Value, upper.Value) && value < Math.Max(lower.Value, upper.Value)))
                    return Arithmetic(nameof(SheetTableEvidence.Value));
                var error = SheetPrecision.InterpolationError(lower.Value, upper.Value);
                if (table.Quantity == SheetTableQuantity.KFactor
                        ? error > 1e-10
                        : !SheetPrecision.KnownLength(value, error, requireSign: table.Quantity == SheetTableQuantity.BendAllowance))
                    return Arithmetic(nameof(SheetTableEvidence.Value));
            }
        }

        rule = AsRule(table, target, value);
        evidence = new(SheetStrip.TableMethod, table, lower, upper, value, interpolate);
        return null;
    }

    private static SheetRule AsRule(SheetBendTable table, double turn, double value) =>
        new(table.Reference, table.Conditions, table.ThicknessMm, table.InsideRadiusMm, turn,
            KFactor: table.Quantity == SheetTableQuantity.KFactor ? value : null,
            BendAllowanceMm: table.Quantity == SheetTableQuantity.BendAllowance ? value : null,
            BendDeductionMm: table.Quantity == SheetTableQuantity.BendDeduction ? value : null);
}

