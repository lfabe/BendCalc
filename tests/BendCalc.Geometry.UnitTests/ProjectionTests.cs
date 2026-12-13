using BendCalc.Geometry;

namespace BendCalc.Geometry.UnitTests;

internal static partial class Program
{
    private static void ProjectionTests()
    {
        foreach (var fixture in Cases)
        {
            Run("Recover every basis from reversed geometry / " + fixture.Key, () =>
            {
                var input = fixture.Value with { Reverse = true, Mirror = true, RotationRadians = 0.78 };
                var m = Valid(Builder.Build(input));
                var template = TemplateCatalog.All.Single(t => t.Id == input.TemplateId);
                foreach (var layout in template.Layouts.Where(l => l.Variant == input.Variant))
                {
                    foreach (int index in new[] { 0, 1, 2 })
                    {
                        var preferred = layout.Fields.Select(f => f.Keys[Math.Min(index, f.Keys.Count - 1)]).ToArray();
                        var projected = Project(m, layout, preferred);
                        Check(preferred.ToHashSet().SetEquals(projected.Keys), "Wrong radius or angle base.");
                        var rebuilt = Valid(Builder.Build(input with { Parameters = projected, Basis = layout.Basis }));
                        Near(m.Length, rebuilt.Length, "projected length");
                        for (int i = 0; i < m.Segments.Count; i++)
                        {
                            Near(m.Segments[i].Start.X, rebuilt.Segments[i].Start.X, "projected x");
                            Near(m.Segments[i].End.Y, rebuilt.Segments[i].End.Y, "projected y");
                            Near(m.Segments[i].SweepRadians, rebuilt.Segments[i].SweepRadians, "sweep", 1e-12);
                        }
                        foreach (string key in projected.Keys)
                        {
                            var links = Linked(input.TemplateId, key);
                            Check(links.Count > 0 && links.All(id => m.Segments.Any(e => e.Id == id)),
                                "Missing or invalid binding: " + key);
                        }
                    }
                }
            });
        }

        Run("Outside P projection has flat caps and linked legs", () =>
        {
            var m = Valid(Builder.Build(Cases["GEO-T03"]));
            var outer = TemplateCatalog.All.Single(t => t.Id == "GEO-T03").Layouts.Single(l => l.Basis == "outer");
            var result = Project(m, outer, null);
            Near(98, result["W"], "outside width");
            Near(59, result["Hout"], "outside height");
            Near(6, result["R"], "axis radius");
            Check(Linked("GEO-T03", "H").ToHashSet().SetEquals(["S1", "S3"]), "Symmetry link lost.");
            Check(Linked("GEO-T03", "Rin").ToHashSet().SetEquals(["A1", "A2"]), "Radius link lost.");
            var vertex = Vertex(m.Segments[1]);
            Near(0, vertex!.Value.X, "vertex x");
            Near(-56, vertex.Value.Y, "vertex y");
            Check(Vertex(m.Segments[0]) is null, "A straight got a virtual vertex.");
            Check(Vertex(Valid(Builder.Build(Cases["GEO-T08"])).Segments[0]) is null,
                "A return got a virtual vertex.");
        });

        Run("Topology change requires new input", () =>
        {
            var m = Valid(Builder.Build(Cases["GEO-T08"]));
            var next = TemplateCatalog.All.Single(t => t.Id == "GEO-T08").Layouts.Single(l => l.Variant == "equalLegs");
            try { Project(m, next, null); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("The projection invented legs.");
        });
    }

    private static IReadOnlyDictionary<string, double> Project(GeometryModel model, TemplateLayout layout, IEnumerable<string>? keys) =>
        TemplateProjector.Project(model, layout, keys);
    private static IReadOnlyList<string> Linked(string id, string name) =>
        TemplateProjector.LinkedSegments(id, name);
    private static Point2? Vertex(Segment segment) => TemplateProjector.VirtualVertex(segment);
}
