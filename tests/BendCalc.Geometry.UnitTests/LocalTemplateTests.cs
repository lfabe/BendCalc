using System.Text.Json;

namespace BendCalc.Geometry.UnitTests;

internal static partial class Program
{
    private static void LocalTemplateTests()
    {
        // Expressions are stored as data here. These lists are the mm/radian output of F-05.
        static CoordinateValue[] Values(double y = -56, double r = 6) =>
            [new("Y", CoordinateDimension.Length, y), new("R", CoordinateDimension.Length, r)];
        static CoordinateTemplateSnapshot Draft() => new(new Guid("126ffdd0-b0e5-4e12-ae85-9fd719d120d1"),
            1, "Скоба", Half(),
            [
                new("Y", CoordinateDimension.Length, "-56 mm", -90, -30),
                new("R", CoordinateDimension.Length, "6 mm", 4, 20)
            ],
            [
                new("Y", CoordinateField.EndY, "leg"),
                new("Y", CoordinateField.EndY, "bridge"),
                new("R", CoordinateField.Radius, "turn")
            ]);
        static CoordinateTemplate Open(CoordinateTemplateSnapshot draft, CoordinateValue[] values)
        {
            var result = CoordinateTemplate.Open(draft, values);
            Check(result.IsValid && result.Template is not null, string.Join("; ", result.Diagnostics));
            return result.Template!;
        }
        static void Refused(CoordinatePublication p, string code)
        {
            Check(!p.IsValid && p.Template is null && p.Diagnostics.Any(x => x.Code == code),
                $"Expected publication error {code}; {string.Join("; ", p.Diagnostics)}");
        }

        Run("F02 / one parameter governs two geometric targets", () =>
        {
            var v1 = Open(Draft(), Values());
            var m = Valid(v1.Solve(Values(-60)));
            Near(188 + 6 * Math.PI, m.Length, "revised row length");
            Near(-60, m.Segments[3].Start.Y, "bridge Y");
            Check(m.TemplateVersion == "1" && m.TemplateId!.Contains(v1.Snapshot.Id.ToString("N"), StringComparison.Ordinal),
                "Lost local ID/version.");
            Near(180 + 6 * Math.PI, v1.Example.Length, "default result unchanged");
        });
        Run("F02 / snapshot does not alias source lists", () =>
        {
            var draft = Draft();
            var steps = draft.Example.Steps.ToArray();
            var parameters = draft.Parameters.ToArray();
            var bindings = draft.Bindings.ToArray();
            var v1 = Open(draft with { Example = draft.Example with { Steps = steps },
                Parameters = parameters, Bindings = bindings }, Values());
            steps[0] = steps[0] with { Id = "deleted" };
            parameters[0] = parameters[0] with { Expression = "90 mm" };
            bindings[0] = bindings[0] with { StepId = "lost" };
            Near(180 + 6 * Math.PI, Valid(v1.Solve(Values())).Length, "immutable snapshot");
            Check(v1.Snapshot.Parameters[0].Expression == "-56 mm", "Expression overwritten.");
        });
        Run("F02 / old project can reopen after next publication", () =>
        {
            var old = Open(Draft(), Values());
            var saved = JsonSerializer.Serialize(old.Snapshot);
            var next = old.Snapshot with { Version = 2, Example = Half(-60),
                Parameters = [old.Snapshot.Parameters[0] with { Expression = "-60 mm" }, old.Snapshot.Parameters[1]] };
            var v2 = old.Revise(next, Values(-60));
            Check(v2.IsValid && v2.Template!.Snapshot.Version == 2, "Revision failed.");
            Near(188 + 6 * Math.PI, v2.Template!.Example.Length, "new example");
            var restored = Open(JsonSerializer.Deserialize<CoordinateTemplateSnapshot>(saved)!, Values());
            Near(180 + 6 * Math.PI, restored.Example.Length, "old example");
            Check(restored.Snapshot.Version == 1 && old.Snapshot.Version == 1, "Old snapshot upgraded silently.");
            Refused(old.Revise(next with { Version = 1 }, Values(-60)), "BC-004");
            Refused(old.Revise(next with { Id = Guid.Empty }, Values(-60)), "BC-004");
        });
        Run("F02 / incompatible schema is not silently upgraded", () =>
            Refused(CoordinateTemplate.Open(Draft() with { SchemaVersion = 2 }, Values()), "BC-016"));
        Run("F02 / binding uses IDs rather than row indices", () =>
        {
            var d = Draft();
            var steps = d.Example.Steps.ToArray();
            steps[0] = steps[0] with { Id = "replacement" };
            Refused(CoordinateTemplate.Open(d with { Example = d.Example with { Steps = steps } }, Values()), "BC-004");
        });
        Run("F02 / no duplicate target or replacement of unknown fields", () =>
        {
            var d = Draft();
            Refused(CoordinateTemplate.Open(d with { Bindings = [.. d.Bindings, d.Bindings[0]] }, Values()), "BC-004");
            Refused(CoordinateTemplate.Open(d with { Bindings = [new("Y", CoordinateField.Radius, "leg")] }, Values()), "BC-004");
            Refused(CoordinateTemplate.Open(d with { Bindings = [new("Y", (CoordinateField)99, "leg")] }, Values()), "BC-004");
            Refused(CoordinateTemplate.Open(d with { Bindings = [new("R", CoordinateField.OriginY, "leg")] }, Values()), "BC-004");
            Refused(CoordinateTemplate.Open(d with { Bindings = [new("unbound", CoordinateField.EndY, "leg")] }, Values()), "BC-009");
        });
        Run("F02 / non-finite, missing, extra, duplicate and dimensionally wrong values", () =>
        {
            var v = Open(Draft(), Values());
            Invalid("BC-009", v.Solve([Values()[0]]));
            Invalid("BC-009", v.Solve([.. Values(), new("Z", CoordinateDimension.Length, 0)]));
            Invalid("BC-009", v.Solve([Values()[0], Values()[0]]));
            Invalid("BC-009", v.Solve([Values()[0], new("R", CoordinateDimension.Angle, 6)]));
            Invalid("BC-009", v.Solve(Values(double.NaN)));
            Invalid("BC-009", v.Solve(Values(-91)));
        });
        Run("F02 / example must agree with resolved defaults", () =>
            Refused(CoordinateTemplate.Open(Draft(), Values(-60)), "BC-004"));
        Run("F02 / binding names must be unambiguous F05 identifiers", () =>
        {
            var d = Draft();
            var p = d.Parameters[0] with { Name = "Y+1" };
            var b = d.Bindings.Select(x => x.Name == "Y" ? x with { Name = p.Name } : x).ToArray();
            var sample = Values();
            sample[0] = sample[0] with { Name = p.Name };
            Refused(CoordinateTemplate.Open(d with { Parameters = [p, d.Parameters[1]], Bindings = b }, sample), "BC-009");
        });
        Run("F02 / angles in radians, length and radius bases retained", () =>
        {
            var chain = new CoordinateRequest([
                new("s", CoordinateKind.Line, LengthMm: 30),
                new("a", CoordinateKind.Arc, RadiusMm: 3, SweepRadians: Math.PI / 2, Basis: RadiusBasis.Inner),
                new("e", CoordinateKind.Line, LengthMm: 20)
            ], Section.Round(6), new(0, 0), 0);
            var draft = Draft() with { Example = chain,
                Parameters = [new("A", CoordinateDimension.Length, "30 mm"),
                    new("q", CoordinateDimension.Angle, "90 deg"),
                    new("R", CoordinateDimension.Length, "A / 10")],
                Bindings = [new("A", CoordinateField.Length, "s"), new("R", CoordinateField.Radius, "a"),
                    new("q", CoordinateField.Sweep, "a")] };
            CoordinateValue[] sample = [new("A", CoordinateDimension.Length, 30),
                new("q", CoordinateDimension.Angle, Math.PI / 2), new("R", CoordinateDimension.Length, 3)];
            var template = Open(draft, sample);
            Near(50 + 3 * Math.PI, template.Example.Length, "inner to axis");
            var m = Valid(template.Solve([sample[0] with { Magnitude = 40 },
                sample[1] with { Magnitude = -Math.PI / 3 }, sample[2] with { Magnitude = 4 }]));
            Near(60 + 7 * Math.PI / 3, m.Length, "changed dependency");
            Refused(CoordinateTemplate.Open(draft with { Bindings = [new("A", CoordinateField.Sweep, "a")] }, sample), "BC-009");
        });
        Run("F02 / joint updates of placement, section, symmetry and physical pins", () =>
        {
            var d = Draft();
            var shape = d.Example with { Pins = [new("mirror/leg", X: 92)] };
            var draft = d with { Example = shape,
                Parameters = [new("W", CoordinateDimension.Length, "46 mm"),
                    new("X", CoordinateDimension.Length, "2 * W"), new("D", CoordinateDimension.Length, "6 mm")],
                Bindings = [new("W", CoordinateField.SymmetryX), new("W", CoordinateField.EndX, "bridge"),
                    new("X", CoordinateField.PinX, "mirror/leg"), new("D", CoordinateField.SectionSize)] };
            CoordinateValue[] sample = [new("W", CoordinateDimension.Length, 46),
                new("X", CoordinateDimension.Length, 92), new("D", CoordinateDimension.Length, 6)];
            var v = Open(draft, sample);
            var wider = Valid(v.Solve([sample[0] with { Magnitude = 51 }, sample[1] with { Magnitude = 102 },
                sample[2] with { Magnitude = 8 }]));
            Near(190 + 6 * Math.PI, wider.Length, "wider axis");
            Near(110, wider.MaterialBounds.Width, "wider contour");
            Invalid("BC-004", v.Solve([sample[0] with { Magnitude = 51 }, sample[1], sample[2]]));
        });
    }
}
