using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

/// <summary>Exact signed samples or explicit piecewise linear interpolation. Never extrapolates.</summary>
public static class Springback
{
    public const int MaximumSamples = 100_000;

    public static CalculationOutcome<SpringbackEstimate> Evaluate(SpringbackInput? input)
    {
        var method = CalculationMethods.Springback;
        CalculationOutcome<SpringbackEstimate> Reject(CalculationDiagnostic d) =>
            CalculationOutcome<SpringbackEstimate>.Invalid(method, d);

        if (input is null) return Reject(Missing(nameof(SpringbackInput)));
        var target = input.TargetReleasedRad;
        if (!ValidTurn(target)) return Reject(Angle(nameof(input.TargetReleasedRad)));
        if (input.Profile is not { } profile) return Reject(Missing(nameof(input.Profile)));
        if (CheckProfile(profile.Reference) is { } referenceError) return Reject(referenceError);
        if (input.ProfileId != profile.Reference.Id || input.ProfileVersion != profile.Reference.Version)
            return Reject(Scope(nameof(input.Profile), "Выбрана другая запись или редакция профиля.",
                "Восстановите точно указанную версию с исходными замерами."));
        if (CheckScope(input.Scope) is { } inputError) return Reject(inputError);
        if (CheckScope(profile.Scope) is { } scopeError) return Reject(scopeError);
        if (CheckConditions(input.Scope.Conditions, profile.Scope.Conditions) is { } mismatch) return Reject(mismatch);
        if (input.Scope.RadiusBasis != profile.Scope.RadiusBasis || input.Scope.RadiusMm != profile.Scope.RadiusMm)
            return Reject(Scope(nameof(input.Scope.RadiusMm), "Радиус или его база отличаются от условий профиля.",
                "Выберите замеры для заданного радиуса с той же базой."));
        if (!Enum.IsDefined(profile.Interpolation))
            return Reject(Scope(nameof(profile.Interpolation), "Неизвестный способ интерполяции.",
                "Используйте точный узел или явно разрешённую линейную интерполяцию."));
        if (profile.Points.IsDefaultOrEmpty || profile.Points.Length > MaximumSamples)
            return Reject(Scope(nameof(profile.Points), "Отсутствует таблица или превышен лимит измерений.",
                $"Нужен профиль с числом замеров от 1 до {MaximumSamples}."));

        // Validate the entire table, including points away from the requested node.
        // Sort only a local copy: the original measurement order remains available for audit.
        for (var i = 0; i < profile.Points.Length; i++)
        {
            var p = profile.Points[i];
            if (!ValidTurn(p.ReleasedRad)) return Reject(Angle($"Points[{i}].ReleasedRad"));
            if (!ValidTurn(p.LoadedRad)) return Reject(Angle($"Points[{i}].LoadedRad"));
            if (Math.Sign(p.ReleasedRad) != Math.Sign(p.LoadedRad) ||
                Math.Sign(p.ReleasedRad) != Math.Sign(profile.Points[0].ReleasedRad))
                return Reject(Scope($"Points[{i}]", "В измерениях смешаны направления гиба.",
                    "Используйте согласованные знаковые повороты для одного направления."));
        }
        var points = profile.Points.ToArray();
        Array.Sort(points, static (a, b) => a.ReleasedRad.CompareTo(b.ReleasedRad));
        for (var i = 1; i < points.Length; i++)
        {
            var prev = points[i - 1];
            var current = points[i];
            if (current == prev) continue; // consistent duplicate; never averaged
            if (current.ReleasedRad == prev.ReleasedRad || current.LoadedRad <= prev.LoadedRad)
                return Reject(Scope(nameof(profile.Points), "Неоднозначные или немонотонные измерения.",
                    "Сверьте пары: с ростом свободного поворота должен возрастать нагруженный."));
        }

        if (target < points[0].ReleasedRad || target > points[^1].ReleasedRad)
            return Reject(Scope(nameof(input.TargetReleasedRad), "Заданный угол вне измеренного диапазона.",
                "Добавьте проверенный замер для этого диапазона. Экстраполяция запрещена."));

        var index = Array.FindIndex(points, p => p.ReleasedRad >= target);
        var upper = points[index];
        if (upper.ReleasedRad == target)
            return CalculationOutcome<SpringbackEstimate>.Profiled(method,
                new(target, upper.LoadedRad, upper.LoadedRad - target, false, upper, upper, profile.Reference));
        if (profile.Interpolation != InterpolationRule.PiecewiseLinear)
            return Reject(Scope(nameof(profile.Interpolation), "Нет точного замера. Интерполяция не разрешена.",
                "Выберите измеренный угол либо отдельную версию профиля с линейной интерполяцией."));

        var lower = points[index - 1];
        var fraction = (target - lower.ReleasedRad) / (upper.ReleasedRad - lower.ReleasedRad);
        var loaded = Math.FusedMultiplyAdd(fraction, upper.LoadedRad - lower.LoadedRad, lower.LoadedRad);
        if (!(loaded > lower.LoadedRad && loaded < upper.LoadedRad))
            return Reject(Arithmetic(nameof(SpringbackEstimate.LoadedRad)));
        return CalculationOutcome<SpringbackEstimate>.Profiled(method,
            new(target, loaded, loaded - target, true, lower, upper, profile.Reference));
    }

    private static CalculationDiagnostic? CheckScope(SpringbackScope? scope)
    {
        if (scope is null) return Missing(nameof(SpringbackScope));
        if (scope.Convention != AngleConvention.TurnRadians)
            return Basis(nameof(scope.Convention), "Нужны знаковые повороты в радианах, а не углы между полками.");
        if (scope.RadiusBasis is not (SpringbackRadiusBasis.Inside or SpringbackRadiusBasis.Centerline))
            return Basis(nameof(scope.RadiusBasis), "Укажите внутренний или осевой радиус.");
        if (scope.RadiusBasis == SpringbackRadiusBasis.Centerline && !Positive(scope.RadiusMm))
            return Radius(nameof(scope.RadiusMm), "> 0");
        return NonNegative(scope.RadiusMm) ? null : Radius(nameof(scope.RadiusMm));
    }
}
