using System.Collections.Immutable;
using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

internal static class MassCalculation
{
    internal readonly record struct Values(MassBasis Basis, double? ProductKg, double? BlankKg);

    internal static bool IsNamedProfile(MassSection? section) =>
        section is { Kind: MassSectionKind.Profile, SizeMm: null, HeightMm: null, WallMm: null }
        && !string.IsNullOrWhiteSpace(section.Designation);

    private static bool SameSection(MassSection requested, MassSection? recorded) =>
        IsNamedProfile(requested)
            ? IsNamedProfile(recorded) && requested.Designation == recorded!.Designation
            : recorded is not null && requested.Kind == recorded.Kind && requested.SizeMm == recorded.SizeMm
                && requested.HeightMm == recorded.HeightMm && requested.WallMm == recorded.WallMm
                && recorded.Designation is null && recorded.ActualAreaMm2 is null
                && recorded.AreaSource is null && recorded.AreaVersion is null;

    internal static CalculationDiagnostic? SectionArea(MassSection? section, out double? area)
    {
        area = null;
        if (section is null) return Missing(nameof(BlankInput.Section));
        if (section.Kind == MassSectionKind.Profile)
        {
            if (string.IsNullOrWhiteSpace(section.Designation)) return Missing("Section.Designation");
            if (section.SizeMm.HasValue || section.HeightMm.HasValue || section.WallMm.HasValue)
                return Basis("Section", "Не подменяйте площадь профиля габаритным прямоугольником.");
            if (section.ActualAreaMm2 is not double actual)
                return section.AreaSource is null && section.AreaVersion is null ? null : Missing("Section.ActualAreaMm2");
            if (!Positive(actual))
                return new("BC-002", DiagnosticSeverity.Error, "Section.ActualAreaMm2",
                    "Действительная площадь профиля должна быть положительной и конечной.",
                    "Укажите площадь в мм² по документу на профиль.");
            if (string.IsNullOrWhiteSpace(section.AreaSource) || string.IsNullOrWhiteSpace(section.AreaVersion))
                return Scope("Section.AreaSource", "Не подтверждена площадь профиля.",
                    "Укажите источник и редакцию или используйте документированную погонную массу.");
            if (double.IsSubnormal(actual)) return Arithmetic(nameof(BlankResult.SectionAreaMm2));
            area = actual;
            return null;
        }
        if (!Enum.IsDefined(section.Kind) || section.Kind == MassSectionKind.Unspecified)
            return Basis("Section.Kind", "Выберите известный тип сечения.");
        if (section.Designation is not null || section.ActualAreaMm2.HasValue || section.AreaSource is not null ||
            section.AreaVersion is not null || (section.Kind != MassSectionKind.Rectangle && section.HeightMm.HasValue) ||
            (section.Kind != MassSectionKind.RoundTube && section.WallMm.HasValue))
            return Basis("Section", "Не смешивайте размеры и параметры разных типов сечений.");
        if (section.SizeMm is not double size) return Missing("Section.SizeMm");
        if (!Positive(size)) return Length("Section.SizeMm");
        double result;
        switch (section.Kind)
        {
            case MassSectionKind.Round:
                result = Product([Math.PI / 4, size, size]);
                break;
            case MassSectionKind.Square:
                result = size * size;
                break;
            case MassSectionKind.Rectangle:
                if (section.HeightMm is not double height) return Missing("Section.HeightMm");
                if (!Positive(height)) return Length("Section.HeightMm");
                result = size * height;
                break;
            case MassSectionKind.Hexagon:
                result = Product([Math.Sqrt(3) / 2, size, size]);
                break;
            case MassSectionKind.RoundTube:
                if (section.WallMm is not double wall) return Missing("Section.WallMm");
                if (!Positive(wall) || wall >= size / 2) return Length("Section.WallMm", "0 < t < D/2");
                // Factored annulus area avoids subtracting nearly equal squared diameters.
                result = Product([Math.PI, wall, size - wall]);
                break;
            default:
                return Basis("Section.Kind", "Выберите поддерживаемое сечение.");
        }
        if (!Positive(result) || double.IsSubnormal(result)) return Arithmetic(nameof(BlankResult.SectionAreaMm2));
        area = result;
        return null;
    }

    internal static Values Calculate(BlankInput input, double? area, double? blank, bool areaError,
        ImmutableArray<CalculationDiagnostic>.Builder issues)
    {
        Values Reject(CalculationDiagnostic d)
        {
            issues.Add(d);
            return default;
        }

        if (input.Density is not null && input.LinearWeight is not null)
            return Reject(Scope("MassBasis", "Одновременно выбраны два способа расчёта массы.",
                "Оставьте либо плотность и площадь, либо погонную массу."));

        MassBasis basis;
        if (input.LinearWeight is { } line)
        {
            if (line.Kind == MaterialDataKind.Published)
                return Reject(Scope(nameof(input.LinearWeight), "В поставке нет справочных значений погонной массы.",
                    "Введите пользовательскую запись с источником, редакцией и точным сечением."));
            if (!Matches(input, line.Id, line.Designation, line.State, line.Source, line.Version, line.Kind) ||
                !SameSection(input.Section, line.Section))
                return Reject(Inapplicable(nameof(input.LinearWeight)));
            if (!Positive(line.LinearWeightKgPerM))
                return Reject(BadProperty("LinearWeight.LinearWeightKgPerM", line.Unit));
            if (double.IsSubnormal(line.LinearWeightKgPerM)) return Reject(Arithmetic("LinearWeight.LinearWeightKgPerM"));
            basis = MassBasis.LinearWeight;
        }
        else if (input.Density is { } density)
        {
            if (!Matches(input, density.Id, density.Designation, density.State, density.Source, density.Version, density.Kind) ||
                (density.Kind == MaterialDataKind.Published && !DensityCatalog.SupportsSection(density, input.Section)))
                return Reject(Inapplicable(nameof(input.Density)));
            if (!Positive(density.DensityKgPerM3))
                return Reject(BadProperty("Density.DensityKgPerM3", density.Unit));
            if (double.IsSubnormal(density.DensityKgPerM3)) return Reject(Arithmetic("Density.DensityKgPerM3"));
            if (areaError) return default; // SectionArea already reported the unavailable area.
            if (area is null)
                return Reject(Scope("Section.ActualAreaMm2", "Нет подтверждённой площади сечения.",
                    "Укажите действительную площадь профиля либо документированную погонную массу."));
            basis = MassBasis.DensityAndArea;
        }
        else
            return Reject(new("BC-010", DiagnosticSeverity.Warning, nameof(input.Density),
                "Масса не рассчитана: не указана плотность или погонная масса.",
                "Выберите запись материала или введите погонную массу с источником."));

        double? Evaluate(double length, string target)
        {
            var value = basis == MassBasis.LinearWeight
                ? Product([input.LinearWeight!.LinearWeightKgPerM, length, 1e-3])
                : Product([input.Density!.DensityKgPerM3, area!.Value, length, 1e-9]);
            if (Positive(value) && !double.IsSubnormal(length) && !double.IsSubnormal(value)) return value;
            issues.Add(Arithmetic(target));
            return null;
        }

        var product = Evaluate(input.GeometricLengthMm, nameof(BlankResult.ProductMassKg));
        var stock = blank.HasValue ? Evaluate(blank.Value, nameof(BlankResult.BlankMassKg)) : null;
        return new(product.HasValue || stock.HasValue ? basis : MassBasis.Unavailable, product, stock);
    }

    private static bool Matches(BlankInput input, string id, string designation, string state,
        string source, string version, MaterialDataKind kind) =>
        !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(designation) &&
        !string.IsNullOrWhiteSpace(state) && !string.IsNullOrWhiteSpace(source) &&
        !string.IsNullOrWhiteSpace(version) && kind != MaterialDataKind.Unspecified && Enum.IsDefined(kind) &&
        (kind == MaterialDataKind.Published || !DensityCatalog.IsReservedId(id)) &&
        (input.MaterialId is null || input.MaterialId == id) &&
        (input.MaterialState is null || input.MaterialState == state);

    private static CalculationDiagnostic Inapplicable(string field) =>
        Scope(field, "Нет применимой записи для материала, состояния и сечения.",
            "Проверьте идентификатор, размер, единицу, состояние, источник и редакцию. " +
            "Собственные данные сохраните с отдельным идентификатором и источником.");

    private static CalculationDiagnostic BadProperty(string field, string unit) =>
        new("BC-002", DiagnosticSeverity.Error, field, "Свойство должно быть положительным и конечным.",
            $"Проверьте значение и единицы: {unit}.");

    // Inputs are validated finite and positive. Aggregate binary exponents separately:
    // an intermediate ρ·A may overflow even though the mass in kg is representable.
    private static double Product(ReadOnlySpan<double> factors)
    {
        double significand = 1;
        var exponent = 0;
        foreach (var factor in factors)
        {
            var power = Math.ILogB(factor);
            significand *= Math.ScaleB(factor, -power);
            exponent += power;
        }
        return Math.ScaleB(significand, exponent);
    }
}
