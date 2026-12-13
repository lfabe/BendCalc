using System.Text;
using BendCalc.Geometry;

namespace BendCalc.Dxf.UnitTests;

internal static partial class Program
{
    private static int passed, failed;

    private static int Main(string[] args)
    {
        SelectionTests();
        CurveTests();
        MalformedTests();
        ExportTests();
        BoundaryTests();
        if (args is ["--emit"] && failed == 0) EmitForExternalReader();
        Console.WriteLine($"BendCalc.Dxf: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            ++passed;
            Console.WriteLine("OK   " + name);
        }
        catch (Exception ex)
        {
            ++failed;
            Console.Error.WriteLine($"FAIL {name} / {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual, double tolerance = 1e-6)
    {
        Check(double.IsFinite(actual) && Math.Abs(expected - actual) <= tolerance,
            $"Expected {expected:R}, got {actual:R}.");
    }

    private static GeometryModel Valid(DxfImportResult outcome, bool partial = false)
    {
        Check(outcome.IsValid && outcome.Model is not null, "Invalid: " + string.Join("; ", outcome.Diagnostics));
        Check(outcome.IsPartial == partial && outcome.Model!.IsPartial == partial, "Partial state not propagated.");
        return outcome.Model!;
    }

    private static void Invalid(DxfImportResult outcome, string code = "BC-015") =>
        Check(!outcome.IsValid && outcome.Model is null && outcome.Diagnostics.Any(d => d.Code == code),
            $"Expected {code}, got {string.Join("; ", outcome.Diagnostics)}");

    private static byte[] Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".dxf"));

    // Literal group-code pairs, independent of the production DXF writer.
    private static byte[] FileBytes(string records, int? units = 4)
    {
        string header = units is null ? "" : $"0 SECTION 2 HEADER 9 $INSUNITS 70 {units} 0 ENDSEC ";
        string file = header + "0 SECTION 2 ENTITIES " + records + " 0 ENDSEC 0 EOF";
        return Encoding.ASCII.GetBytes(string.Join("\n", file.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) + "\n");
    }

    private static DxfSelection Select(DxfDocument d, string layer, DxfPathKind kind = DxfPathKind.Axis) =>
        new(d.ModelIds(layer), Section.Round(6), kind, Confirmed: true);

    private static DxfImportResult ReadPath(byte[] bytes, string layer = "PATH")
    {
        var d = Inspect(bytes);
        return Import(d, Select(d, layer));
    }

    private static DxfDocument Inspect(byte[] source) => DxfExchange.Inspect(source);
    private static DxfImportResult Import(DxfDocument d, DxfSelection s) =>
        DxfExchange.Import(d, s);
    private static byte[] Export(GeometryModel m, bool include = true,
        IReadOnlyList<DxfLine>? bends = null, IReadOnlyList<DxfLine>? aux = null) =>
        DxfExchange.Export(m, include, bends, aux);
    private static byte[] Flat(double l, double w, IReadOnlyList<double> b, IReadOnlyList<double>? a = null) =>
        DxfExchange.ExportFlatPattern(l, w, b, a);
}
