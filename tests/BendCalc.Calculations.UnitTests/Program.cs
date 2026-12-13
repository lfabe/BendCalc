using BendCalc.Calculations;

namespace BendCalc.Calculations.UnitTests;

// Exit 0 only when every registered test has executed and passed. Any exception
// fails that case; continue so individual requirement failures remain visible.
internal static partial class Program
{
    private static int passed, failed;
    private static readonly ProfileReference Demo = new(
        "demo", "1", "ADR-0001", "BendCalc", new DateOnly(2026, 12, 13), ProfileStatus.Demonstration);
    private static readonly BendConditions Context = new(
        "M", "S", "Полоса 2 мм", "поперёк", "Станок 1", "Инструмент 1", "Воздушная гибка");

    private static int Main()
    {
        SheetTests();
        TubeTests();
        SpringbackTests();
        BlankTests();
        WindingTests();
        SheetStripTests();
        Console.WriteLine($"Calculations: {passed} passed; {failed} failed");
        return passed > 0 && failed == 0 ? 0 : 1;
    }

    private static void Case(string name, Action run)
    {
        try
        {
            run();
            passed++;
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception e)
        {
            failed++;
            Console.Error.WriteLine($"FAIL {name}: {e.Message}");
        }
    }

    private static double Rad(double degrees) => double.DegreesToRadians(degrees);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual, double absoluteTolerance = 1e-10)
    {
        Require(double.IsFinite(actual) && Math.Abs(expected - actual) <= absoluteTolerance,
            $"expected {expected:R} ± {absoluteTolerance:R}, got {actual:R}");
    }

    private static T Good<T>(CalculationOutcome<T> outcome, CalculationStatus status = CalculationStatus.Geometric)
        where T : class
    {
        Require(outcome.Status == status && !outcome.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error),
            $"expected {status}, got {outcome.Status}: {string.Join("; ", outcome.Diagnostics.Select(d => d.Reason))}");
        return outcome.Value ?? throw new InvalidOperationException("valid outcome has no value");
    }

    private static CalculationDiagnostic Bad<T>(CalculationOutcome<T> outcome, string code, string? parameter = null)
        where T : class
    {
        Require(outcome.Status == CalculationStatus.Invalid && outcome.Value is null, "unexpected valid numeric result");
        var error = outcome.Diagnostics.FirstOrDefault(d => d.Code == code && d.Severity == DiagnosticSeverity.Error &&
            !string.IsNullOrWhiteSpace(d.Reason) && !string.IsNullOrWhiteSpace(d.Parameter) &&
            !string.IsNullOrWhiteSpace(d.Correction) && (parameter is null || d.Parameter == parameter));
        return error ?? throw new InvalidOperationException(
            $"expected {code} {parameter}; got {string.Join("; ", outcome.Diagnostics.Select(d => $"{d.Code} {d.Parameter}"))}");
    }
}
