using BendCalc.Geometry;

namespace BendCalc.Geometry.UnitTests;

internal static partial class Program
{
    private static void InputTests()
    {
        Run("Catalog / defaults and required alternatives", () =>
        {
            var names = new HashSet<string>();
            foreach (var template in TemplateCatalog.All)
            {
                Check(names.Add(template.Id) && Cases.ContainsKey(template.Id), "Missing or duplicate template.");
                var layout = template.Layouts[0];
                var request = new TemplateRequest(template.Id, template.Defaults, Section.Round(6),
                    layout.Basis, layout.Variant, template.Version);
                var actual = Valid(Builder.Build(request));
                var expected = Valid(Builder.Build(Cases[template.Id]));
                Near(expected.Length, actual.Length, "default length");
                foreach (var field in layout.Fields)
                {
                    var bad = new Dictionary<string, double>(template.Defaults);
                    foreach (var key in field.Keys) bad.Remove(key);
                    Invalid("BC-001", Builder.Build(request with { Parameters = bad }));
                }
            }
            Check(names.Count == 10, "Catalog lost a form.");
        });

        void Equivalent(string fixture, TemplateRequest variant)
        {
            Run(fixture + " / " + variant.Basis + " / " + string.Join(",", variant.Parameters.Keys), () =>
            {
                var expected = Valid(Builder.Build(Cases[fixture]));
                var actual = Valid(Builder.Build(variant));
                Near(expected.Length, actual.Length, "length");
                Check(expected.Segments.Count == actual.Segments.Count, "Altered topology.");
                for (int i = 0; i < expected.Segments.Count; i++)
                {
                    var a = expected.Segments[i];
                    var b = actual.Segments[i];
                    Check(a.Id == b.Id, "Unstable IDs.");
                    Near(a.End.X, b.End.X, "x");
                    Near(a.End.Y, b.End.Y, "y");
                    Near(a.SweepRadians, b.SweepRadians, "sweep", 1e-12);
                }
            });
        }

        Equivalent("GEO-T02", T("GEO-T02", new() { ["A"] = 40, ["B"] = 25, ["Rin"] = 5, ["beta"] = 120 }));
        Equivalent("GEO-T02", T("GEO-T02", new() {
            ["V1"] = 44.618802153517006, ["V2"] = 29.618802153517006, ["R"] = 8, ["alpha"] = 60
        }, "axisVertex"));
        Equivalent("GEO-T03", T("GEO-T03", new() { ["W"] = 98, ["Hout"] = 59, ["Rin"] = 3 }, "outer"));
        Equivalent("GEO-T03", T("GEO-T03", new() { ["Wax"] = 92, ["Hax"] = 56, ["R"] = 6 }, "axis"));
        Equivalent("GEO-T03", T("GEO-T03", new() { ["Win"] = 86, ["Hin"] = 53, ["Rout"] = 9 }, "inner"));
        Equivalent("GEO-T04", T("GEO-T04", new() {
            ["W"] = 91, ["Hout1"] = 54, ["Hout2"] = 68, ["Rin1"] = 3, ["Rout2"] = 12
        }, "outer"));
        Equivalent("GEO-T06", T("GEO-T06", new() {
            ["E1"] = 23, ["E2"] = 30, ["D1"] = 49, ["D2"] = 58, ["Wlegs"] = 91,
            ["R1"] = 6, ["R2"] = 7, ["R3"] = 8, ["R4"] = 9
        }, "outer"));
        Equivalent("GEO-T10", T("GEO-T10", new() {
            ["V1"] = 44.618802153517006, ["V2"] = 73.76093777724795, ["V3"] = 39.14213562373095,
            ["R1"] = 8, ["R2"] = 10, ["alpha1"] = 60, ["alpha2"] = 45
        }, "axisVertex"));

        Run("G0 / P tangent points, radii and subtotals", () =>
        {
            var m = Valid(Builder.Build(Cases["GEO-T03"]));
            Near(180, m.StraightLength, "straight");
            Near(6 * Math.PI, m.ArcLength, "arcs");
            Check(m.Segments.Count == 5, "Wrong number of bends.");
            var a = m.Segments[1];
            Near(0, a.Start.X, "start.x");
            Near(-50, a.Start.Y, "start.y");
            Near(6, a.Center!.Value.X, "center.x");
            Near(-50, a.Center.Value.Y, "center.y");
            Near(6, a.End.X, "end.x");
            Near(-56, a.End.Y, "end.y");
            Near(3, m.LeftBoundary[1].Radius!.Value, "inside");
            Near(9, m.RightBoundary[1].Radius!.Value, "outside");
        });

        Run("Independent Z bend angles and signs", () =>
        {
            var m = Valid(Builder.Build(T("GEO-T05", new() {
                ["A"] = 25, ["B"] = 36, ["C"] = 28, ["R1"] = 7, ["R2"] = 10, ["alpha1"] = 60, ["alpha2"] = 45
            })));
            Near(Math.PI / 12, m.Segments[^1].EndHeadingRadians, "heading", 1e-12);
            Near(13, m.LeftBoundary[3].Radius!.Value, "outside on right turn");
        });

        TemplateRequest Z(double gap) => T("GEO-T05", new() {
            ["V1"] = 30, ["V2"] = gap, ["V3"] = 35, ["R1"] = 7, ["R2"] = 10, ["alpha1"] = 90, ["alpha2"] = 90
        }, "axisVertex");

        Run("Adjacent setbacks: 1 mm gap survives", () => Near(1, Valid(Builder.Build(Z(18))).Segments[2].Length, "B"));
        Run("Adjacent setbacks: no line", () => Invalid("BC-005", Builder.Build(Z(17))));
        Run("Adjacent setbacks: overlap", () => Invalid("BC-005", Builder.Build(Z(16))));

        void Reject(string name, string code, TemplateRequest request) =>
            Run(name, () => Invalid(code, Builder.Build(request)));

        Reject("Missing H", "BC-001", T("GEO-T03", new() { ["B"] = 80, ["Rin"] = 3 }));
        Reject("Missing independent height", "BC-001", T("GEO-T04", new() {
            ["W"] = 91, ["Hout1"] = 54, ["R1"] = 6, ["R2"] = 9
        }, "outer"));
        Reject("Negative diameter", "BC-002", Cases["GEO-T03"] with { Section = Section.Round(-2) });
        Reject("Zero straight", "BC-002", T("GEO-T01", new() { ["L"] = 0 }));
        Reject("NaN dimension", "BC-002", T("GEO-T01", new() { ["L"] = double.NaN }));
        Reject("Wrong angle", "BC-003", T("GEO-T02", new() {
            ["A"] = 30, ["B"] = 35, ["alpha"] = 180, ["R"] = 8
        }));
        Reject("Outer radius incompatible with section", "BC-003", T("GEO-T09", new() {
            ["Rout"] = 2, ["phi"] = 60
        }));
        Reject("Collapsed inner boundary", "BC-008", T("GEO-T08", new() { ["R"] = 3 }, variant: "arcOnly"));
        Reject("Both angles", "BC-004", T("GEO-T02", new() {
            ["A"] = 40, ["B"] = 25, ["R"] = 8, ["alpha"] = 60, ["beta"] = 120
        }));
        Reject("Redundant radii", "BC-004", T("GEO-T03", new() {
            ["H"] = 50, ["B"] = 80, ["R"] = 6, ["Rin"] = 3
        }));
        Reject("Unexpected width", "BC-004", T("GEO-T03", new() {
            ["H"] = 50, ["B"] = 80, ["Rin"] = 3, ["W"] = 98
        }));
        Reject("Incorrect U topology", "BC-004", T("GEO-T08", new() { ["R"] = 10, ["H"] = 30 }, variant: "arcOnly"));
        Reject("Unknown basis", "BC-004", Cases["GEO-T03"] with { Basis = "old" });
        Reject("Unknown template", "BC-004", Cases["GEO-T01"] with { TemplateId = "GEO-T11" });
        Reject("Unknown version", "BC-016", Cases["GEO-T01"] with { Version = "2.0.0" });
        Reject("Not enough room on P", "BC-005", T("GEO-T03", new() {
            ["W"] = 18, ["Hout"] = 59, ["Rin"] = 3
        }, "outer"));
        Reject("Disappearing foot", "BC-005", T("GEO-T06", new() {
            ["E1"] = 23, ["E2"] = 30, ["D1"] = 18, ["D2"] = 58, ["Wlegs"] = 91,
            ["R1"] = 6, ["R2"] = 7, ["R3"] = 8, ["R4"] = 9
        }, "outer"));
        Reject("Zero hook tail", "BC-002", T("GEO-T07", new() { ["A"] = 52, ["C"] = 0, ["R"] = 12 }));
        Reject("Zero equal legs", "BC-002", T("GEO-T08", new() { ["R"] = 10, ["H"] = 0 }, variant: "equalLegs"));
        Reject("No turns in a segment", "BC-003", T("GEO-T09", new() { ["R"] = 20, ["phi"] = 360 }));
        Reject("Wrong trapezoid angle", "BC-003", T("GEO-T10", new() {
            ["H1"] = 40, ["B"] = 65, ["H2"] = 35, ["R1"] = 8, ["R2"] = 10, ["alpha1"] = 60, ["alpha2"] = 90
        }));

        Run("Rectangle / projected thickness follows orientation", () =>
        {
            var r = Cases["GEO-T03"];
            var flat = Valid(Builder.Build(r with { Section = Section.Rectangle(6, 14, 0) }));
            var edge = Valid(Builder.Build(r with { Section = Section.Rectangle(6, 14, Math.PI / 2) }));
            Near(6, flat.Segments[1].Radius!.Value, "flat radius");
            Near(10, edge.Segments[1].Radius!.Value, "edge radius");
        });
        Run("Hexagon / orientation from a flat normal", () =>
        {
            var r = Cases["GEO-T03"];
            Near(3, Valid(Builder.Build(r with { Section = Section.Hexagon(6, 0) })).HalfWidth, "flat");
            Near(3.4641016151377546,
                Valid(Builder.Build(r with { Section = Section.Hexagon(6, Math.PI / 6) })).HalfWidth, "corner");
        });
    }
}
