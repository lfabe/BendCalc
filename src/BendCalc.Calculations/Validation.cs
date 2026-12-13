namespace BendCalc.Calculations;

internal static class Validation
{
    internal static bool Positive(double x) => double.IsFinite(x) && x > 0;
    internal static bool NonNegative(double x) => double.IsFinite(x) && x >= 0;
    internal static bool ValidTurn(double x) => Math.Abs(x) is > 0 and < Math.PI;

    internal static CalculationDiagnostic Missing(string parameter) =>
        new("BC-001", DiagnosticSeverity.Error, parameter, "Не задан обязательный параметр.",
            "Введите значение и укажите единицы измерения.");

    internal static CalculationDiagnostic Length(string parameter, string constraint = "> 0") =>
        new("BC-002", DiagnosticSeverity.Error, parameter, $"Требуется конечный размер в мм: {constraint}.",
            "Проверьте знак, величину и единицы длины.");

    internal static CalculationDiagnostic Radius(string parameter, string constraint = "≥ 0") =>
        new("BC-003", DiagnosticSeverity.Error, parameter, $"Недопустимый радиус: требуется конечное значение {constraint} мм.",
            "Проверьте величину и базу радиуса.");

    internal static CalculationDiagnostic Angle(string parameter) =>
        new("BC-003", DiagnosticSeverity.Error, parameter, "Угол поворота вне интервала 0 < |θ| < π.",
            "Укажите знаковое изменение направления в радианах, а не угол между полками.");

    internal static CalculationDiagnostic Basis(string parameter, string required) =>
        new("BC-004", DiagnosticSeverity.Error, parameter, "Размерная база не определена или не поддерживается.",
            required);

    internal static CalculationDiagnostic Scope(string parameter, string reason, string correction) =>
        new("BC-012", DiagnosticSeverity.Error, parameter, reason, correction);

    internal static CalculationDiagnostic Arithmetic(string parameter) =>
        new("BC-013", DiagnosticSeverity.Error, parameter,
            "Проверка расчёта не пройдена: переполнение, потеря точности или несовместимые значения.",
            "Проверьте масштаб, единицы и разрешение входных данных.");

    internal static CalculationDiagnostic? CheckProfile(ProfileReference? profile)
    {
        if (profile is null) return Missing(nameof(ProfileReference));
        string? field =
            string.IsNullOrWhiteSpace(profile.Id) ? nameof(profile.Id) :
            string.IsNullOrWhiteSpace(profile.Version) ? nameof(profile.Version) :
            string.IsNullOrWhiteSpace(profile.Source) ? nameof(profile.Source) :
            string.IsNullOrWhiteSpace(profile.Author) ? nameof(profile.Author) :
            profile.Date == default ? nameof(profile.Date) :
            profile.Status == ProfileStatus.Unspecified || !Enum.IsDefined(profile.Status) ? nameof(profile.Status) : null;

        return field is null ? null : Scope($"Profile.{field}", "Неполное или неизвестное происхождение параметров.",
            "Укажите идентификатор, версию, источник, автора, дату и статус данных.");
    }

    internal static CalculationDiagnostic? CheckConditions(BendConditions? requested, BendConditions? recorded)
    {
        if (requested is null || recorded is null) return Missing(nameof(BendConditions));
        static bool Same(string a, string b) => !string.IsNullOrWhiteSpace(a) && a == b;
        string? field =
            !Same(requested.Material, recorded.Material) ? nameof(requested.Material) :
            !Same(requested.MaterialState, recorded.MaterialState) ? nameof(requested.MaterialState) :
            !Same(requested.Section, recorded.Section) ? nameof(requested.Section) :
            !Same(requested.Orientation, recorded.Orientation) ? nameof(requested.Orientation) :
            !Same(requested.Machine, recorded.Machine) ? nameof(requested.Machine) :
            !Same(requested.Tool, recorded.Tool) ? nameof(requested.Tool) :
            !Same(requested.Process, recorded.Process) ? nameof(requested.Process) : null;

        return field is null ? null : Scope($"Conditions.{field}", "Условие гибки не задано или отличается от профиля.",
            "Проверьте материал, состояние, сечение, ориентацию, станок, инструмент и технологию.");
    }
}
