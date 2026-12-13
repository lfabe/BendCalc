using System.Globalization;
using BendCalc.Geometry;

namespace BendCalc.Geometry.UnitTests;

// Dependency-free, non-interactive runner. A missing case or missing oracle fails the process.
internal static partial class Program
{
    private static int passed;
    private static int failed;

    private static int Main()
    {
        Run("G2 / independent CSV", OracleTests);
        InputTests();
        ChainTests();
        ProjectionTests();
        InvariantTests();
        ReviewRegressions();
        CoordinateTests();
        LocalTemplateTests();
        Console.WriteLine($"BendCalc.Geometry: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            ++passed;
            Console.WriteLine($"OK   {name}");
        }
        catch (Exception error)
        {
            ++failed;
            Console.Error.WriteLine($"FAIL {name}: {error.GetType().Name}: {error.Message}");
        }
    }

    private static IGeometryBuilder Builder { get; } = new GeometryBuilder();

    private static TemplateRequest T(string id, Dictionary<string, double> inputs, string basis = "tangent",
        string? variant = null) => new(id, inputs, Section.Round(6), basis, variant);

    private static void Check(bool test, string reason)
    {
        if (!test) throw new InvalidOperationException(reason);
    }

    private static void Near(double expected, double actual, string label, double abs = 1e-6)
    {
        double tolerance = Math.Max(abs, 1e-10 * Math.Max(Math.Abs(expected), Math.Abs(actual)));
        Check(double.IsFinite(actual) && double.IsFinite(expected) && Math.Abs(expected - actual) <= tolerance,
            $"{label}: expected {expected:R}, got {actual:R}, tolerance {tolerance:R}.");
    }

    private static GeometryModel Valid(GeometryOutcome result)
    {
        Check(result.IsValid && result.Model is not null && result.Diagnostics.Count == 0,
            "Expected valid geometry; " + string.Join("; ", result.Diagnostics));
        return result.Model!;
    }

    private static void Invalid(string code, GeometryOutcome result)
    {
        Check(!result.IsValid && result.Model is null, $"Expected {code}, got a valid model.");
        Check(result.Diagnostics.Any(d => d.Code == code && !string.IsNullOrWhiteSpace(d.Target)
            && !string.IsNullOrWhiteSpace(d.Message) && !string.IsNullOrWhiteSpace(d.Hint)),
            $"Expected {code} with target, message and hint, got {string.Join("; ", result.Diagnostics)}.");
    }

    // Inputs are specified in docs/TEMPLATES.md §3, not taken from catalog defaults.
    private static readonly Dictionary<string, TemplateRequest> Cases = new()
    {
        ["GEO-T01"] = T("GEO-T01", new() { ["L"] = 120 }),
        ["GEO-T02"] = T("GEO-T02", new() { ["A"] = 40, ["B"] = 25, ["R"] = 8, ["alpha"] = 60 }),
        ["GEO-T03"] = T("GEO-T03", new() { ["H"] = 50, ["B"] = 80, ["Rin"] = 3 }),
        ["GEO-T04"] = T("GEO-T04", new() { ["H1"] = 45, ["B"] = 70, ["H2"] = 56, ["R1"] = 6, ["R2"] = 9 }),
        ["GEO-T05"] = T("GEO-T05", new() { ["A"] = 25, ["B"] = 36, ["C"] = 28,
            ["R1"] = 7, ["R2"] = 10, ["alpha1"] = 60, ["alpha2"] = 60 }),
        ["GEO-T06"] = T("GEO-T06", new() { ["A"] = 20, ["H1"] = 30, ["B"] = 70,
            ["H2"] = 35, ["C"] = 24, ["R1"] = 6, ["R2"] = 7, ["R3"] = 8, ["R4"] = 9 }),
        ["GEO-T07"] = T("GEO-T07", new() { ["A"] = 52, ["C"] = 19, ["R"] = 12 }),
        ["GEO-T08"] = T("GEO-T08", new() { ["R"] = 10 }, variant: "arcOnly"),
        ["GEO-T08-L30"] = T("GEO-T08", new() { ["R"] = 10, ["H"] = 30 }, variant: "equalLegs"),
        ["GEO-T09"] = T("GEO-T09", new() { ["R"] = 20, ["phi"] = 270 }),
        ["GEO-T10"] = T("GEO-T10", new() { ["H1"] = 40, ["B"] = 65, ["H2"] = 35,
            ["R1"] = 8, ["R2"] = 10, ["alpha1"] = 60, ["alpha2"] = 45 })
    };

    private static void OracleTests()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "geometry-oracles.csv"));
        var seen = new HashSet<string>();
        var columns = lines[0].Split(',');
        Check(columns.Length == 13 && columns[0] == "id", "Wrong CSV schema.");
        foreach (var line in lines.Skip(1))
        {
            var row = line.Split(',');
            string id = row[0];
            Check(row.Length == columns.Length && Cases.ContainsKey(id) && seen.Add(id), $"Bad fixture: {line}");
            var expected = row[1..].Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            Run("oracle " + id, () =>
            {
                var request = Cases[id];
                var model = Valid(Builder.Build(request));
                var last = model.Segments[^1];
                var a = model.AxisBounds;
                var m = model.MaterialBounds;
                double[] actual =
                [
                    model.Length, last.End.X, last.End.Y, last.EndHeadingRadians * 180 / Math.PI,
                    a.MinX, a.MinY, a.MaxX, a.MaxY, m.MinX, m.MinY, m.MaxX, m.MaxY
                ];
                for (int i = 0; i < expected.Length; ++i)
                {
                    if (i == 3)
                        Near(0, Math.IEEERemainder(actual[i] - expected[i], 360) * Math.PI / 180,
                            "heading, rad", 1e-10);
                    else
                        Near(expected[i], actual[i], columns[i + 1]);
                }
                Check(model.TemplateId == request.TemplateId && model.TemplateVersion == "1.0.0",
                    "Model lost template identity.");
                Check(model.Segments.Select(e => e.Id).Distinct().Count() == model.Segments.Count,
                    "Duplicate segment IDs.");
                Near(model.Length, model.StraightLength + model.ArcLength, "subtotals");
                Check(model.LeftBoundary.Count == model.Segments.Count &&
                      model.RightBoundary.Count == model.Segments.Count &&
                      model.EndCaps.Count == 2, "Wrong contour topology.");
            });
        }
        Check(seen.SetEquals(Cases.Keys), "Missing catalog fixture.");
    }
}
