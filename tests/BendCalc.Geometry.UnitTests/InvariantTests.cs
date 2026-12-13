using BendCalc.Geometry;

namespace BendCalc.Geometry.UnitTests;

internal static partial class Program
{
    private static void InvariantTests()
    {
        foreach (var (id, request) in Cases)
        {
            Run("INV / scale, rotate and translate / " + id, () =>
            {
                var original = Valid(Builder.Build(request));
                double angle = 37 * Math.PI / 180;
                var (sin, cos) = Math.SinCos(angle);
                foreach (double k in new[] { 0.1, 10, 1000 })
                {
                    var scaled = request.Parameters.ToDictionary(x => x.Key, x =>
                        char.IsLower(x.Key[0]) ? x.Value : x.Value * k);
                    var m = Valid(Builder.Build(request with
                    {
                        Parameters = scaled, Section = Section.Round(6 * k),
                        Origin = new(137, -92), RotationRadians = angle
                    }));
                    Near(original.Length * k, m.Length, "scaled length");
                    for (int i = 0; i < original.Segments.Count; i++)
                    {
                        var p = original.Segments[i].End;
                        Near(137 + k * (cos * p.X - sin * p.Y), m.Segments[i].End.X, "placed x");
                        Near(-92 + k * (sin * p.X + cos * p.Y), m.Segments[i].End.Y, "placed y");
                    }
                }
            });
        }

        Run("BRACKET / all 12 base combinations", () =>
        {
            foreach (var (key, radius) in new[] { ("Rin", 3), ("R", 6), ("Rout", 9) })
            foreach (var (basis, height, width, h, w) in new[]
            {
                ("tangent", "H", "B", 50, 80), ("outer", "Hout", "W", 59, 98),
                ("axis", "Hax", "Wax", 56, 92), ("inner", "Hin", "Win", 53, 86)
            })
            {
                var m = Valid(Builder.Build(T("GEO-T03", new() { [key] = radius, [height] = h, [width] = w }, basis)));
                Near(180 + 6 * Math.PI, m.Length, "length");
                Near(98, m.MaterialBounds.Width, "outside width");
                Near(59, m.MaterialBounds.Height, "outside height");
                Point2[] ends = [new(0, -50), new(6, -56), new(86, -56), new(92, -50), new(92, 0)];
                for (int i = 0; i < ends.Length; ++i)
                {
                    Near(ends[i].X, m.Segments[i].End.X, "x");
                    Near(ends[i].Y, m.Segments[i].End.Y, "y");
                }
            }
        });
        Run("NEG-007 / crossing", () => Invalid("BC-007", Builder.Build(NegativeChain(30, false))));
        Run("NEG-008 / contour only", () => Invalid("BC-008", Builder.Build(NegativeChain(15, true))));
        Run("NEG-008 / rotate rectangle", () =>
        {
            var input = NegativeChain(14, true);
            Valid(Builder.Build(input with { Section = Section.Rectangle(4, 8, 0) }));
            Invalid("BC-008", Builder.Build(input with { Section = Section.Rectangle(4, 8, Math.PI / 2) }));
        });
        Run("Section orientation is required", () => Invalid("BC-004",
            Builder.Build(Cases["GEO-T03"] with { Section = new Section(SectionKind.Rectangle, 4, 8) })));
        Run("Overflowed sum", () => Invalid("BC-002", Builder.Build(new ChainRequest(
            [new Straight("s1", 1e308), new Straight("s2", 1e308)], Section.Round(6)))));
        Run("Below, on and above straight tolerance", () =>
        {
            double eps = new Tolerances().PositionMm;
            TemplateRequest Sample(double n) => T("GEO-T01", new() { ["L"] = n * eps });
            Invalid("BC-002", Builder.Build(Sample(.5)));
            Invalid("BC-002", Builder.Build(Sample(1)));
            var m = Valid(Builder.Build(Sample(2)));
            Check(m.Length > 0 && m.Length == 2 * eps, "Tiny positive length was lost.");
        });
        Run("Projector rejects ambiguous radius preference", () =>
        {
            var m = Valid(Builder.Build(Cases["GEO-T03"]));
            var layout = TemplateCatalog.All.Single(t => t.Id == "GEO-T03").Layouts[0];
            try { TemplateProjector.Project(m, layout, ["R", "Rin"]); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Two simultaneous radius preferences accepted.");
        });
    }

    private static ChainRequest NegativeChain(double down, bool withLowerLeg)
    {
        const double q = Math.PI / 2;
        List<ChainElement> parts =
        [
            new Straight("S1", 40), new Arc("A1", 5, q), new Straight("S2", 20),
            new Arc("A2", 5, q), new Straight("S3", 9), new Arc("A3", 5, q), new Straight("S4", down)
        ];
        if (withLowerLeg) parts.AddRange([new Arc("A4", 5, -q), new Straight("S5", 10)]);
        return new(parts, Section.Round(6));
    }
}
