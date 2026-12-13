using System.Collections.Immutable;
using System.Numerics;
using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

/// <summary>Consumes an unrounded, validated path. No inference from a drawing or display text.</summary>
public static class BlankCalculator
{
    public const int MaximumAllowances = 10_000;

    public static MethodCard Method { get; } = new(
        "blank.additive", "1.0.0", "Заготовка с отдельными припусками и теоретической массой",
        "Полная длина L, припуски со знаком aᵢ и поправка Δ (мм); площадь A (мм²); плотность ρ (кг/м³) либо μ (кг/м).",
        "Геометрическая и выбранная длины, Σaᵢ, Δ и Lзаг (мм); A (мм²); массы детали и заготовки (кг).",
        "Lзаг = L + Δ + Σaᵢ. Без отдельной поправки Lзаг = L + Σaᵢ. " +
        "Для каждой длины x = L или Lзаг: m = ρ·A·x·10⁻⁹ либо m = μ·x·10⁻³. " +
        "A: круг πd²/4; квадрат a²; прямоугольник b·h; шестигранник √3·s²/2 по размеру под ключ; " +
        "труба π·t·(D−t); профиль — указанная действительная площадь.",
        "Постоянное сечение. Масса детали не учитывает неизвестное снятие материала или изменение сечения. " +
        "Частичная сумма не даёт полную заготовку. Эффект, включённый в метод, повторно не добавляется.",
        "BendCalc §7.1, §7.5: аддитивный баланс длины, площади сечений и преобразование единиц.",
        "Геометрическая модель или явная поправка пользователя; не подтверждение пригодности станка.",
        "ADD: L=180+6π мм; два припуска по +1,5 мм; без Δ получаем Lзаг=183+6π мм.");

    public static BlankResult Calculate(BlankInput? input)
    {
        var issues = ImmutableArray.CreateBuilder<CalculationDiagnostic>();
        var rows = input is not null && !input.Allowances.IsDefault ? input.Allowances : [];
        double? geometry = null, included = null, area = null, total = null, delta = null, blank = null;
        var state = BlankCorrectionState.NotSpecified;
        var status = CalculationStatus.Invalid;
        var mass = new MassCalculation.Values();

        BlankResult Finish() => new(Method, status, issues.ToImmutable(), geometry, included, total, delta, blank,
            area, mass.ProductKg, mass.BlankKg, state, mass.Basis, rows, input?.Correction, input?.Density, input?.LinearWeight);

        BlankResult Reject(CalculationDiagnostic diagnostic)
        {
            issues.Add(diagnostic);
            return Finish();
        }

        if (input is null) return Reject(Missing(nameof(BlankInput)));
        if (!Positive(input.GeometricLengthMm)) return Reject(Length(nameof(input.GeometricLengthMm)));
        geometry = input.GeometricLengthMm;
        if (input.PartialLengthMm is double subset && (!NonNegative(subset) || subset > geometry))
            return Reject(Length(nameof(input.PartialLengthMm), "0 ≤ Lвыбр ≤ L"));
        included = input.PartialLengthMm ?? geometry;
        var sectionError = MassCalculation.SectionArea(input.Section, out area);
        if (sectionError is not null)
        {
            // A profile is identified by its designation, not by optional area evidence.
            // A bad area blocks only area-dependent values, never an independent linear mass.
            if (sectionError.Code != "BC-013" && !MassCalculation.IsNamedProfile(input.Section))
                return Reject(sectionError);
            issues.Add(sectionError);
        }

        if (Accumulate(input, out total, out var sum) is { } rowError)
            issues.Add(rowError);
        else if (ApplyCorrection(input, out state, out delta) is { } correctionError)
            issues.Add(correctionError);
        else if (input.PartialLengthMm.HasValue)
            status = CalculationStatus.Partial;
        else
        {
            if (delta.HasValue) sum.Add(delta.Value);
            if (!sum.IsPositive)
                issues.Add(Length(nameof(BlankResult.BlankLengthMm)));
            else if (!sum.TryGetValue(out var length))
                issues.Add(Arithmetic(nameof(BlankResult.BlankLengthMm)));
            else
            {
                blank = length;
                status = delta.HasValue ? CalculationStatus.Profiled : CalculationStatus.Geometric;
                if (state == BlankCorrectionState.NotSpecified)
                    issues.Add(new("BC-011", DiagnosticSeverity.Warning, nameof(input.Correction),
                        "Технологическая поправка не учтена. Длина является геометрической оценкой.",
                        "При наличии применимого профиля введите поправку и её основание."));
            }
        }

        // A bad allowance blocks only the blank. Absence of density blocks only the masses.
        if (input.PartialLengthMm is null)
            mass = MassCalculation.Calculate(input, area, blank, sectionError is not null, issues);
        return Finish();
    }

    private static CalculationDiagnostic? Accumulate(BlankInput input, out double? allowanceTotal, out LengthSum path)
    {
        path = new LengthSum();
        path.Add(input.GeometricLengthMm);
        allowanceTotal = null;
        if (input.Allowances.IsDefault) return Missing(nameof(input.Allowances));
        if (input.Allowances.Length > MaximumAllowances)
            return Scope(nameof(input.Allowances), "Слишком много припусков.",
                $"Укажите не более {MaximumAllowances} отдельных операций.");

        var additions = new LengthSum();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var effect = input.Correction?.EffectId ?? input.Correction?.Profile?.Id;
        for (int i = 0; i < input.Allowances.Length; i++)
        {
            var row = input.Allowances[i];
            var key = $"Allowances[{i}]";
            if (row is null) return Missing(key);
            if (string.IsNullOrWhiteSpace(row.Id)) return Missing($"{key}.Id");
            if (string.IsNullOrWhiteSpace(row.Purpose)) return Missing($"{key}.Purpose");
            if (string.IsNullOrWhiteSpace(row.Basis)) return Missing($"{key}.Basis");
            if (string.IsNullOrWhiteSpace(row.Operation)) return Missing($"{key}.Operation");
            if (!double.IsFinite(row.LengthMm) || row.LengthMm == 0)
                return Length($"{key}.LengthMm", "aᵢ ≠ 0");
            if (!ids.Add(row.Id.Trim()) || row.Id.Trim() == effect?.Trim())
                return Scope($"{key}.Id", "Один и тот же эффект указан несколько раз.",
                    "Проверьте идентификаторы припусков и технологической поправки.");
            additions.Add(row.LengthMm);
            path.Add(row.LengthMm);
        }
        if (!additions.TryGetValue(out var subtotal)) return Arithmetic(nameof(BlankResult.AllowanceTotalMm));
        allowanceTotal = subtotal;
        return null;
    }

    private static CalculationDiagnostic? ApplyCorrection(
        BlankInput input, out BlankCorrectionState state, out double? delta)
    {
        delta = null;
        state = input.CorrectionAlreadyIncluded ? BlankCorrectionState.IncludedInMethod : BlankCorrectionState.NotSpecified;
        if (input.Correction is not { } correction) return null;
        if (input.CorrectionAlreadyIncluded)
            return Scope(nameof(input.Correction), "Методика уже учитывает технологическую поправку.",
                "Удалите отдельную поправку, в том числе явно заданный ноль.");
        if (!double.IsFinite(correction.LengthMm))
            return Length("Correction.LengthMm", "конечная поправка со знаком");
        if (string.IsNullOrWhiteSpace(correction.Basis)) return Missing("Correction.Basis");
        if (string.IsNullOrWhiteSpace(correction.Operation)) return Missing("Correction.Operation");
        if (correction.EffectId is not null && string.IsNullOrWhiteSpace(correction.EffectId))
            return Missing("Correction.EffectId");
        if (CheckProfile(correction.Profile) is { } profileError) return profileError;
        state = BlankCorrectionState.Additive;
        delta = correction.LengthMm;
        return null;
    }

    // Every finite binary64 length is an integer number of 2^-1074 mm units.
    // Accumulate those units exactly, so even the sign of a tiny residual is
    // independent of operation order. The row limit bounds the integer to 2112 bits.
    private struct LengthSum
    {
        private BigInteger units;
        internal readonly bool IsPositive => units.Sign > 0;

        internal void Add(double term)
        {
            var bits = BitConverter.DoubleToUInt64Bits(term);
            var exponent = (int)((bits >> 52) & 0x7ff);
            var mantissa = bits & ((1UL << 52) - 1);
            if (exponent != 0) mantissa |= 1UL << 52;
            var amount = (BigInteger)mantissa << Math.Max(0, exponent - 1);
            units += (bits >> 63) == 0 ? amount : -amount;
        }

        internal readonly bool TryGetValue(out double value)
        {
            var magnitude = BigInteger.Abs(units);
            var shift = Math.Max(0, (int)magnitude.GetBitLength() - 53);
            var significand = magnitude >> shift;
            if (shift > 0)
            {
                // Round once, ties to even. A carry into bit 54 is an exact power of two.
                var discarded = magnitude - (significand << shift);
                var halfway = BigInteger.One << (shift - 1);
                if (discarded > halfway || discarded == halfway && !significand.IsEven)
                    ++significand;
            }
            value = Math.ScaleB((double)significand, shift - 1074);
            if (units.Sign < 0) value = -value;
            return double.IsFinite(value);
        }
    }
}
