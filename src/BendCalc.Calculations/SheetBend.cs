using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

/// <summary>One isolated bend. Flanges are measured to the outside virtual apex.</summary>
public static class SheetBend
{
    private readonly record struct Shape(double Angle, double Setback, double A, double B)
    {
        internal double Straight => A + B;
        internal double Allowance(SheetGeometry g, double k) =>
            Angle * Math.FusedMultiplyAdd(k, g.ThicknessMm, g.InsideRadiusMm);
        internal double FlatLength(double allowance) => Straight + allowance;
    }

    public static CalculationOutcome<SheetFlat> Calculate(SheetBendInput? input)
    {
        var rule = input?.Rule;
        var count = (rule?.KFactor.HasValue == true ? 1 : 0)
                  + (rule?.BendAllowanceMm.HasValue == true ? 1 : 0)
                  + (rule?.BendDeductionMm.HasValue == true ? 1 : 0);
        var method = count != 1 ? CalculationMethods.SheetSelection :
            rule!.KFactor.HasValue ? CalculationMethods.SheetK :
            rule.BendAllowanceMm.HasValue ? CalculationMethods.SheetBA : CalculationMethods.SheetBD;
        CalculationOutcome<SheetFlat> Reject(CalculationDiagnostic d) => CalculationOutcome<SheetFlat>.Invalid(method, d);

        if (input is null) return Reject(Missing(nameof(SheetBendInput)));
        if (rule is null || count == 0) return Reject(Missing(nameof(input.Rule)));
        if (count != 1)
            return Reject(Scope(nameof(input.Rule), "Для одного гиба выбрано несколько поправок.",
                "Укажите только K, BA или BD."));

        var g = input.Geometry;
        if (Prepare(g, out var shape) is { } geometryError) return Reject(geometryError);
        if (CheckProfile(rule.Profile) is { } profileError) return Reject(profileError);
        if (CheckConditions(input.Conditions, rule.Conditions) is { } mismatch) return Reject(mismatch);
        if (rule.ThicknessMm != g.ThicknessMm || rule.InsideRadiusMm != g.InsideRadiusMm || rule.TurnRad != g.TurnRad)
            return Reject(Scope(nameof(input.Rule), "Толщина, радиус или знаковый поворот отличаются от записи.",
                "Выберите данные именно для заданного гиба."));

        double ba;
        if (rule.KFactor is double k)
        {
            if (!(k is >= 0 and <= 1))
                return Reject(Scope(nameof(rule.KFactor), "Постоянный K вне диапазона [0; 1].",
                    "Проверьте долю толщины и применимость выбранного профиля."));
            ba = shape.Allowance(g, k);
        }
        else if (rule.BendAllowanceMm is double allowance)
        {
            if (!double.IsFinite(allowance))
                return Reject(Scope(nameof(rule.BendAllowanceMm), "Нечисловая длина зоны гиба.", "Проверьте BA в мм."));
            ba = allowance;
        }
        else
        {
            var deduction = rule.BendDeductionMm!.Value;
            if (!double.IsFinite(deduction))
                return Reject(Scope(nameof(rule.BendDeductionMm), "Нечисловой вычет.", "Проверьте BD в мм."));
            ba = 2 * shape.Setback - deduction;
        }

        if (!double.IsFinite(ba)) return Reject(Arithmetic(nameof(SheetFlat.BendAllowanceMm)));
        if (ba <= 0)
            return Reject(Scope(nameof(SheetFlat.BendAllowanceMm), "Длина зоны гиба должна быть положительной.",
                "Проверьте радиус, толщину и значение K, BA или BD."));
        var bd = rule.BendDeductionMm ?? 2 * shape.Setback - ba;
        var flat = shape.FlatLength(ba);
        // Independent equality of actual straights + bend and external dimensions − deduction.
        if (!double.IsFinite(bd) || !(flat > shape.Straight) || !Consistent(flat, g.OutsideAMm + g.OutsideBMm - bd))
            return Reject(Arithmetic(nameof(SheetFlat.FlatLengthMm)));
        return CalculationOutcome<SheetFlat>.Profiled(method,
            new(shape.Setback, shape.A, shape.B, ba, bd, flat, rule));
    }

    public static CalculationOutcome<SheetCalibration> Calibrate(SheetCalibrationInput? input)
    {
        var method = CalculationMethods.SheetInverse;
        CalculationOutcome<SheetCalibration> Reject(CalculationDiagnostic d) =>
            CalculationOutcome<SheetCalibration>.Invalid(method, d);

        if (input is null) return Reject(Missing(nameof(SheetCalibrationInput)));
        var g = input.Geometry;
        if (Prepare(g, out var shape) is { } geometryError) return Reject(geometryError);
        if (!input.ExcludesAllowances)
            return Reject(Scope(nameof(input.ExcludesAllowances), "Нет подтверждения, что припуски исключены.",
                "Укажите чистую измеренную длину одногибового образца без припусков."));
        if (!Positive(input.MeasuredLengthMm)) return Reject(Length(nameof(input.MeasuredLengthMm)));
        if (input.LengthUncertaintyMm is double error && !NonNegative(error))
            return Reject(Length(nameof(input.LengthUncertaintyMm), "≥ 0"));

        // Define the representable interval using the very same operation order as Calculate.
        // Comparing raw K to an epsilon would accept lengths outside this closed interval.
        var lower = shape.FlatLength(shape.Allowance(g, 0));
        var upper = shape.FlatLength(shape.Allowance(g, 1));
        if (!double.IsFinite(upper) || !(upper > lower))
            return Reject(Arithmetic(nameof(SheetCalibration.EffectiveK)));

        var measured = input.MeasuredLengthMm;
        var bd = g.OutsideAMm + g.OutsideBMm - measured;
        var ba = 2 * shape.Setback - bd;
        if (!double.IsFinite(ba)) return Reject(Arithmetic(nameof(SheetCalibration.BendAllowanceMm)));
        var observed = (ba / shape.Angle - g.InsideRadiusMm) / g.ThicknessMm;
        var sensitivity = 1 / (shape.Angle * g.ThicknessMm);
        var uncertainty = input.LengthUncertaintyMm * sensitivity;
        if (!double.IsFinite(observed) || !Positive(sensitivity) || uncertainty is double u && !NonNegative(u))
            return Reject(Arithmetic(nameof(SheetCalibration.EffectiveK)));
        if (measured < lower || measured > upper)
            return Reject(new("BC-012", DiagnosticSeverity.Error, nameof(SheetCalibration.EffectiveK),
                "Измеренная длина вне диапазона для K ∈ [0; 1]. Наблюдаемый K сохранён только для диагностики.",
                "Проверьте полки, радиус, толщину, угол, погрешность длины и применимость постоянного K.", observed, "1"));
        if (ba <= 0 || measured <= shape.Straight)
            return Reject(Scope(nameof(SheetCalibration.BendAllowanceMm), "Образец не даёт положительной длины гиба.",
                "Проверьте длину, размерные базы и припуски."));

        // Only exact matches identify an endpoint. An interior value that has lost
        // all separation from a bound is not a reliable calibration.
        var k = measured == lower ? 0 : measured == upper ? 1 : observed;
        if ((measured > lower && measured < upper && !(k is > 0 and < 1)) ||
            !Consistent(shape.FlatLength(shape.Allowance(g, k)), measured))
            return Reject(Arithmetic(nameof(SheetCalibration.EffectiveK)) with { ObservedValue = observed, Unit = "1" });
        return CalculationOutcome<SheetCalibration>.Geometric(method,
            new(shape.Setback, ba, bd, k, sensitivity, uncertainty));
    }

    private static CalculationDiagnostic? Prepare(SheetGeometry? g, out Shape shape)
    {
        shape = default;
        if (g is null) return Missing(nameof(SheetGeometry));
        if (g.Reference != FlangeReference.OutsideVirtualApex)
            return Basis(nameof(g.Reference), "Нужны обе наружные полки до виртуальной вершины.");
        if (!Positive(g.OutsideAMm)) return Length(nameof(g.OutsideAMm));
        if (!Positive(g.OutsideBMm)) return Length(nameof(g.OutsideBMm));
        if (!Positive(g.ThicknessMm)) return Length(nameof(g.ThicknessMm));
        if (!NonNegative(g.InsideRadiusMm)) return Radius(nameof(g.InsideRadiusMm));
        if (!ValidTurn(g.TurnRad)) return Angle(nameof(g.TurnRad));

        var angle = Math.Abs(g.TurnRad);
        var outerRadius = g.InsideRadiusMm + g.ThicknessMm;
        // tan(π/4) = 1 exactly. The generic libm result can be one ulp smaller,
        // accepting an undersized flange or manufacturing a spurious tiny straight.
        var setback = angle == Math.PI / 2 ? outerRadius : outerRadius * Math.Tan(angle / 2);
        if (!Positive(setback) || outerRadius <= g.InsideRadiusMm || !double.IsFinite(2 * setback))
            return Arithmetic(nameof(SheetFlat.SetbackMm));
        if (g.OutsideAMm < setback || g.OutsideBMm < setback)
            return new("BC-005", DiagnosticSeverity.Error,
                g.OutsideAMm < setback ? nameof(g.OutsideAMm) : nameof(g.OutsideBMm),
                "Полка короче отступа до точки касания.",
                "Увеличьте полку или проверьте угол и радиус.", setback, "мм");
        var a = g.OutsideAMm - setback;
        var b = g.OutsideBMm - setback;
        if (a == g.OutsideAMm || b == g.OutsideBMm || !double.IsFinite(g.OutsideAMm + g.OutsideBMm))
            return Arithmetic(nameof(SheetFlat.SetbackMm));
        shape = new(angle, setback, a, b);
        return null;
    }

    // Numerical consistency only (GEOMETRY.md); never a manufacturing tolerance.
    private static bool Consistent(double x, double y) =>
        Positive(x) && Positive(y) &&
        Math.Abs(x - y) <= Math.Max(1e-6, 1e-10 * Math.Max(Math.Abs(x), Math.Abs(y)));
}
