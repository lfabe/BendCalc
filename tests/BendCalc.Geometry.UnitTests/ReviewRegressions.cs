using BendCalc.Geometry;

namespace BendCalc.Geometry.UnitTests;

internal static partial class Program
{
    private static void ReviewRegressions()
    {
        // The terminal arc's angular residual delta is within tolerance and its x drift is
        // cancelled on the return straight. Each offset edge still drifts by ±(diameter/2)*delta.
        static ChainRequest Track(double diameter, double radius, double delta, double bias = 0) =>
            new([new Straight("a", 500), new Arc("b", radius, Math.PI),
                 new Straight("c", 500 - radius * delta + bias), new Arc("d", radius, Math.PI - delta)],
                Section.Round(diameter), Closed: true);

        void Gap(string name, ChainRequest input, Tolerances? tolerance = null)
        {
            Run("G6 seam / " + name, () =>
            {
                var result = Builder.Build(input, tolerance);
                if (result.Model is { } m)
                {
                    static double Distance(IReadOnlyList<Segment> s) =>
                        double.Hypot(s[0].Start.X - s[^1].End.X, s[0].Start.Y - s[^1].End.Y);
                    throw new InvalidOperationException(
                        $"Accepted gaps axis={Distance(m.Segments):R}, left={Distance(m.LeftBoundary):R}, right={Distance(m.RightBoundary):R}");
                }
                Invalid("BC-006", result);
            });
        }

        Gap("both edges outside default position tolerance", Track(300, 300, 9e-11));
        Gap("custom angle does not loosen position", Track(6, 10, 1e-5), new Tolerances(AngleRadians: 1.1e-5));
        Gap("only one edge / positive bias", Track(300, 300, 4e-11, 6e-9));
        Gap("only one edge / negative bias", Track(300, 300, 4e-11, -6e-9));
        Gap("ordinary diameter, one open edge", new ChainRequest(
            [new Straight("a", 40), new Arc("b", 10, Math.PI), new Straight("c", 40 - 10 * 9e-11 + 9.9e-9),
             new Arc("d", 10, Math.PI - 9e-11)], Section.Round(6), Closed: true));
        Run("G6 seam / inside threshold", () => Valid(Builder.Build(Track(300, 300, 2e-11))));
        Run("G6 seam / short arc is not a ring", () => Invalid("BC-006", Builder.Build(
            new ChainRequest([new Arc("tiny", 20, 1.00000001e-10)], Section.Round(6),
                HeadingRadians: 0.1, Closed: true))));
        Run("G6 seam / both full turn signs remain valid", () =>
        {
            foreach (var q in new[] { Math.Tau, -Math.Tau })
            {
                var m = Valid(Builder.Build(new ChainRequest([new Arc("ring", 20, q)], Section.Round(6),
                    HeadingRadians: 0.1, Closed: true)));
                Near(40 * Math.PI, m.Length, "ring length");
                Check(m.EndCaps.Count == 0, "Ring has a cap.");
            }
        });

        static TemplateRequest NearReturn(string angleKey, double angle) => T("GEO-T02",
            new() { ["A"] = 40.1, ["B"] = 25.2, ["R"] = 8, [angleKey] = angle });
        var layout = TemplateCatalog.All.Single(t => t.Id == "GEO-T02").Layouts.Single(l => l.Basis == "axisVertex");
        Run("G6 projection / cancellation in long virtual dimensions", () =>
        {
            var input = NearReturn("alpha", 179.999999999999);
            var source = Valid(Builder.Build(input));
            IReadOnlyDictionary<string, double> projected;
            try { projected = TemplateProjector.Project(source, layout); }
            catch (ArgumentException) { return; }
            var second = Valid(Builder.Build(input with { Basis = layout.Basis, Parameters = projected }));
            throw new InvalidOperationException($"Unconditioned basis switch accepted: delta L = {second.Length - source.Length:R} mm.");
        });
        Run("G6 projection / supplement lost to rounding", () =>
            Invalid("BC-003", Builder.Build(NearReturn("beta", 1e-15))));
        Run("G6 projection / exterior vertex from a small internal angle", () =>
        {
            var input = T("GEO-T02", new() { ["A"] = 40, ["B"] = 25, ["R"] = 8, ["beta"] = .000001001 });
            var source = Valid(Builder.Build(input));
            IReadOnlyDictionary<string, double> projected;
            try { projected = TemplateProjector.Project(source, layout); }
            catch (ArgumentException) { return; }
            var second = Valid(Builder.Build(input with { Basis = layout.Basis, Parameters = projected }));
            throw new InvalidOperationException($"Lossy change of angle convention: {source.Length:R} → {second.Length:R}.");
        });
        Run("G6 projection / well-conditioned obtuse turn", () =>
        {
            var input = NearReturn("alpha", 179.99) with { Mirror = true, Reverse = true, Origin = new(137, -92) };
            var source = Valid(Builder.Build(input));
            var values = TemplateProjector.Project(source, layout, ["Rout", "beta"]);
            var second = Valid(Builder.Build(input with { Basis = layout.Basis, Parameters = values }));
            Near(source.Length, second.Length, "round-trip length", 1e-8);
            Near(40.1, second.Segments.Single(s => s.Id == "S1").Length, "first tangent", 1e-8);
            Near(25.2, second.Segments.Single(s => s.Id == "S2").Length, "second tangent", 1e-8);
        });

        static ChainRequest Neighbours(double degrees, Point2 origin, bool mirror = false, bool reverse = false) =>
            new([new Arc("a", 10, Math.PI / 3), new Arc("b", 10.00001, Math.PI / 3)],
                Section.Round(6), origin, degrees * Math.PI / 180, mirror, reverse);

        Run("G6 tangent arcs / translated and rotated", () => Valid(Builder.Build(Neighbours(8, new(137, -92)))));
        Run("G6 tangent arcs / shop-scale near-equal radii", () =>
            Valid(Builder.Build(new ChainRequest([new Arc("a", 500, Math.PI / 3), new Arc("b", 500.01, Math.PI / 3)],
                Section.Round(6), new(1000, 0), 10 * Math.PI / 180))));
        Run("G6 tangent arcs / invariance under placement and traversal", () =>
        {
            foreach (double angle in new[] { 0, 8, 37, 91, 173 })
            foreach (var origin in new Point2[] { default, new(137, -92), new(-100000, 20000) })
            foreach (bool mirror in new[] { false, true })
            foreach (bool reverse in new[] { false, true })
            {
                var m = Valid(Builder.Build(Neighbours(angle, origin, mirror, reverse)));
                Near(20.00001 * Math.PI / 3, m.ArcLength, "sum");
                Check(m.Segments[0].End == m.Segments[1].Start, "Neighbour junction moved.");
            }
        });
        Run("G6 tangent arcs / non-adjacent circles can still intersect", () =>
            Invalid("BC-007", Builder.Build(new ChainRequest(
                [new Arc("a", 10, Math.PI), new Arc("b", 8, Math.PI / 2), new Arc("c", 10, Math.PI)],
                Section.Round(6)))));
        Run("G6 tangent arcs / transformed co-circular overlap", () =>
            Invalid("BC-007", Builder.Build(new ChainRequest(
                [new Arc("a", 10, 1.5 * Math.PI), new Arc("b", 10, Math.PI)],
                Section.Round(6), new(137, -92), 8 * Math.PI / 180, Reverse: true))));
        Run("G6 range / large finite heading retains direction", () =>
        {
            // Independent 70-digit trigonometry: 120*(cos(10^12),sin(10^12)).
            foreach (var m in new[]
            {
                Valid(Builder.Build(new ChainRequest([new Straight("s", 120)], Section.Round(6), HeadingRadians: 1e12))),
                Valid(Builder.Build(Cases["GEO-T01"] with { RotationRadians = 1e12 }))
            })
            {
                Near(94.97355622234683, m.Segments[0].End.X, "x");
                Near(-73.34864428522674, m.Segments[0].End.Y, "y");
            }
        });
        Run("G6 range / large hexagon orientation retains projected thickness", () =>
        {
            var source = Valid(Builder.Build(Cases["GEO-T01"] with { Section = Section.Hexagon(6, 1e12) }));
            Near(3.4330353936279149, source.HalfWidth, "six-vertex projection", 1e-8);
        });
    }
}
