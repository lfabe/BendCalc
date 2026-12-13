using System.Security.Cryptography;
using BendCalc.Geometry;

namespace BendCalc.Dxf.UnitTests;

internal static partial class Program
{
    private const string Line = "0 LINE 8 PATH 10 0 20 0 11 30 21 0";

    private static void SelectionTests()
    {
        Run("DX-1 / inventory, model layer, hash, directed tangent", () =>
        {
            byte[] bytes = Fixture("DX-1");
            var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var d = Inspect(bytes);
            Check(d.SourceSha256 == digest && d.Units == DxfUnit.Millimeters, "Source metadata.");
            Check(d.Entities.Count == 5 && d.Entities.Count(e => !e.ModelSpace) == 1, "Paper-space inventory.");
            var selection = Select(d, "path");
            Check(selection.EntityIds.Count == 3, "Model layer selection.");
            var result = Import(d, selection);
            var m = Valid(result);
            Near(40 + 3 * Math.PI, m.Length);
            Near(36, m.Segments[^1].End.X);
            Near(16, m.Segments[^1].End.Y);
            Near(Math.PI / 2, m.Segments[1].SweepRadians, 1e-10);
            Near(30, m.Segments[1].Center!.Value.X);
            Check(result.Trace.Count == 3 && result.Trace[1].EntityId == d.Entities[1].Id,
                "Lost entity association.");
            Check(Convert.ToHexStringLower(SHA256.HashData(bytes)) == digest, "Input changed.");
            var again = Inspect(bytes);
            Check(again.Entities.Select(e => e.Id).SequenceEqual(d.Entities.Select(e => e.Id)), "Unstable IDs.");
        });
        Run("DX-1 / disconnected layers, empty and paper selection", () =>
        {
            var d = Inspect(Fixture("DX-1"));
            var pick = Select(d, "PATH");
            Invalid(Import(d, pick with { EntityIds = d.ModelIds("PATH", "FRAME") }));
            Invalid(Import(d, pick with { EntityIds = [] }));
            Invalid(Import(d, pick with { EntityIds = [d.Entities.Single(e => !e.ModelSpace).Id] }));
            Invalid(Import(d, pick with { EntityIds = ["not-present"] }));
            Invalid(Import(d, pick with { EntityIds = [pick.EntityIds[0], pick.EntityIds[0]] }));
        });
        Run("DX-1 / preview needs confirmation and preserves chosen direction", () =>
        {
            var d = Inspect(Fixture("DX-1"));
            var pick = Select(d, "PATH");
            var preview = Import(d, pick with { Confirmed = false });
            Invalid(preview);
            Check(preview.Trace.Count == 3, "No preview prior to confirmation.");
            Near(30, preview.Trace[1].CenterMm!.Value.X);
            Near(6, preview.Trace[1].RadiusMm!.Value);
            Near(0, preview.Trace[1].StartHeadingRadians, 1e-10);
            Check(preview.Closed == false, "Open path not identified in preview.");
            var m = Valid(Import(d, pick with { Reverse = true }));
            Near(36, m.Segments[0].Start.X);
            Near(0, m.Segments[^1].End.X);
            Near(-Math.PI / 2, m.Segments[1].SweepRadians, 1e-10);
        });
        Run("DX-1 / shuffled records and reversed lines", () =>
        {
            var input = FileBytes("0 ARC 8 PATH 10 30 20 6 40 6 50 270 51 0 " +
                "0 LINE 8 PATH 10 36 20 16 11 36 21 6 0 LINE 8 PATH 10 30 20 0 11 0 21 0");
            var result = ReadPath(input);
            Near(40 + 3 * Math.PI, Valid(result).Length);
            Check(result.Trace.Any(t => t.Reversed), "Direction changes not traced.");
        });
        Run("DX-1 / T branch and gap", () =>
        {
            Invalid(ReadPath(FileBytes(Line + " 0 LINE 8 PATH 10 30 20 0 11 40 21 0 0 LINE 8 PATH 10 30 20 0 11 30 21 20")));
            Invalid(ReadPath(FileBytes(Line + " 0 LINE 8 PATH 10 30.01 20 0 11 40 21 0")));
        });
        Run("DX-1 / no invented fillet at a corner", () =>
            Invalid(ReadPath(FileBytes(Line + " 0 LINE 8 PATH 10 30 20 0 11 30 21 10")), "BC-006"));

        Run("DX-4 / explicit conversion from inches", () =>
        {
            var data = FileBytes("0 LINE 8 PATH 10 0 20 0 11 1.1811023622047245 21 0 " +
                "0 ARC 8 PATH 10 1.1811023622047245 20 0.2362204724409449 40 0.2362204724409449 50 270 51 0 " +
                "0 LINE 8 PATH 10 1.4173228346456694 20 0.2362204724409449 11 1.4173228346456694 21 0.6299212598425197", 1);
            var result = ReadPath(data);
            Near(40 + 3 * Math.PI, Valid(result).Length);
            Check(result.Units == DxfUnit.Inches, "Lost original units.");
        });
        foreach (var unit in new int?[] { null, 0, 999 })
        {
            Run("DX-4 / unknown units " + unit, () =>
            {
                var d = Inspect(FileBytes(Line, unit));
                var pick = Select(d, "PATH");
                Invalid(Import(d, pick), "BC-014");
                Near(762, Valid(Import(d, pick with { Units = DxfUnit.Inches })).Length);
            });
        }
        Run("DX-4 / conflicting units", () =>
        {
            var d = Inspect(FileBytes(Line));
            Invalid(Import(d, Select(d, "PATH") with { Units = DxfUnit.Inches }), "BC-014");
        });
        Run("DX-4 / -Z flips OCS x and sweep, never the WCS line", () =>
        {
            var result = ReadPath(Fixture("DX-4-reflection"));
            var m = Valid(result);
            Near(7, result.PlaneZmm!.Value);
            Near(40 + 3 * Math.PI, m.Length);
            Near(-36, m.Segments[^1].End.X);
            Near(16, m.Segments[^1].End.Y);
            Near(-Math.PI / 2, m.Segments[1].SweepRadians, 1e-10);
        });
        Run("DX-4 / incompatible parallel planes", () =>
            Invalid(ReadPath(FileBytes(Line + " 0 ARC 8 PATH 10 30 20 6 30 1 40 6 50 270 51 0"))));

        Run("DX-5 / unsupported selected entities require named exclusions", () =>
        {
            var d = Inspect(Fixture("DX-5-unsupported"));
            var pick = Select(d, "PATH");
            var rejected = d.Entities.Where(e => e.Layer == "PATH" && !e.Supported).ToArray();
            Check(d.Entities.Count == 7 && rejected.Length == 4 && d.Entities[1].Kind == "CUST_UNKNOWN",
                "An unknown object disappeared.");
            var bad = Import(d, pick);
            Invalid(bad);
            Check(rejected.All(e => bad.Diagnostics.Any(x => x.Target == e.Id && x.Code == "BC-015")),
                "No per-object blocking messages.");
            string[] omit = rejected.Select(e => e.Id).ToArray();
            Invalid(Import(d, pick with { ConfirmedOmissions = omit[..^1] }));
            Invalid(Import(d, pick with { ConfirmedOmissions = [.. omit, "unknown"] }));
            Invalid(Import(d, pick with { ConfirmedOmissions = omit, Confirmed = false }));
            var partial = Import(d, pick with { ConfirmedOmissions = omit });
            Near(20, Valid(partial, partial: true).Length);
            Check(omit.All(id => partial.Diagnostics.Any(x => x.Target == id)), "Exclusions lost.");
            var selected = d.Entities.Where(e => e.Kind == "LINE").Select(e => e.Id).ToArray();
            Near(20, Valid(Import(d, pick with { EntityIds = selected })).Length);
        });
    }
}
