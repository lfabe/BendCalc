using System.Text;
using BendCalc.Geometry;

namespace BendCalc.Dxf.UnitTests;

internal static partial class Program
{
    private static void BoundaryTests()
    {
        ApplicationDataTests();
        OwnerTests();
        ContradictoryCurveTests();
        Run("DX-2 / no implicit closure of an explicitly open polyline", () =>
            Invalid(ReadPath(FileBytes("0 LWPOLYLINE 8 PATH 90 3 70 0 10 0 20 0 42 1 10 20 20 0 42 1 10 0 20 0"))));
        Run("DX-2 / vertex belongs to a different space", () =>
            Invalid(ReadPath(FileBytes("0 POLYLINE 8 PATH 70 0 0 VERTEX 8 PATH 10 0 20 0 410 Layout1 " +
                "0 VERTEX 8 PATH 10 10 20 0 0 SEQEND 8 PATH"))));
        Run("DX-2 / vertex belongs to a different layer", () =>
            Invalid(ReadPath(FileBytes("0 POLYLINE 8 PATH 70 0 0 VERTEX 8 OTHER 10 0 20 0 " +
                "0 VERTEX 8 PATH 10 10 20 0 0 SEQEND 8 PATH"))));
        Run("DX-4 / declared non-supported unit cannot be relabelled", () =>
        {
            var d = Inspect(FileBytes(Line, 7)); // kilometres, not an absent scale
            var pick = Select(d, "PATH");
            Invalid(Import(d, pick with { Units = DxfUnit.Millimeters }), "BC-014");
        });
        Run("DX-4 / unsupported elevation is not silently projected", () =>
            Invalid(ReadPath(FileBytes(Line + " 38 100"))));
        Run("DX-4 / non-finite width on a vertex", () =>
            Invalid(ReadPath(FileBytes("0 POLYLINE 8 PATH 70 0 0 VERTEX 8 PATH 10 0 20 0 40 NaN " +
                "0 VERTEX 8 PATH 10 20 20 0 0 SEQEND 8 PATH"))));
        Run("DX-5 / malformed but balanced BLOCK", () =>
        {
            var d = Inspect(Encoding.ASCII.GetBytes("0\nSECTION\n2\nBLOCKS\n0\nBLOCK\n2\nMISSING_BASE\n" +
                "0\nENDBLK\n0\nENDSEC\n" + Encoding.ASCII.GetString(FileBytes(Line))));
            Check(!d.IsReadable && d.Diagnostics.Any(x => x.Code == "BC-015" && x.IsError),
                "BLOCK lacked a base and flags but the file was still importable.");
        });
        Run("DX-5 / no alternate subclass hidden under LINE", () =>
            Invalid(ReadPath(FileBytes(Line + " 100 AcDbSpline"))));
        Run("DX-5 / unclosed child inside a block definition", () =>
        {
            var bytes = Encoding.ASCII.GetBytes("0\nSECTION\n2\nBLOCKS\n0\nBLOCK\n2\nDETAIL\n70\n0\n" +
                "10\n0\n20\n0\n30\n0\n0\nPOLYLINE\n8\n0\n0\nVERTEX\n8\n0\n10\n0\n20\n0\n" +
                "0\nENDBLK\n0\nENDSEC\n" + Encoding.ASCII.GetString(FileBytes(Line)));
            Check(!Inspect(bytes).IsReadable, "Unterminated polyline inside BLOCK.");
        });
        Run("DX-5 / block insert with attributes is one named exclusion", () =>
        {
            var bytes = FileBytes(Line + " 0 INSERT 5 A 8 PATH 2 DETAIL 66 1 10 1 20 2 " +
                "0 ATTRIB 5 B 8 PATH 1 NAME 0 SEQEND 5 C 8 PATH");
            var d = Inspect(bytes);
            Check(d.IsReadable && d.Entities.Count == 2 && !d.Entities[1].Supported, "Lost INSERT members.");
            var pick = Select(d, "PATH");
            Invalid(Import(d, pick));
            Near(30, Valid(Import(d, pick with { ConfirmedOmissions = ["H:A"] }), true).Length);
        });
        Run("DX-5 / malformed thickness hidden on VERTEX", () =>
            Invalid(ReadPath(FileBytes("0 POLYLINE 8 PATH 70 0 0 VERTEX 8 PATH 10 0 20 0 39 3 " +
                "0 VERTEX 8 PATH 10 10 20 0 0 SEQEND 8 PATH"))));
        Run("DX-5 / no hidden duplicate closure field", () =>
            Invalid(ReadPath(FileBytes("0 LWPOLYLINE 8 PATH 90 2 70 0 70 1 10 0 20 0 10 20 20 0"))));
        Run("DX-5 / no payload after EOF comment", () =>
            Check(!Inspect([.. FileBytes(Line), .. "999\nline\n"u8.ToArray()]).IsReadable, "Trailing comment accepted."));
        Run("DX-5 / large pair count", () =>
        {
            var bytes = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("999\nx\n", 250000))
                + Encoding.ASCII.GetString(FileBytes(Line)));
            Check(!Inspect(bytes).IsReadable, "Comment flood bypassed the group limit.");
        });
        Run("DX-5 / confirmation cannot expand a selection", () =>
        {
            var d = Inspect(Fixture("DX-5-unsupported"));
            var only = d.Entities.Where(e => e.Kind == "LINE").Select(e => e.Id).ToArray();
            var bad = d.Entities.Single(e => e.Kind == "ELLIPSE");
            Invalid(Import(d, new(only, Section.Round(6), DxfPathKind.Axis, true,
                ConfirmedOmissions: [bad.Id])));
        });
        foreach (var template in TemplateCatalog.All)
        {
            Run("DX-6 / invariant placed analytic export " + template.Id, () =>
            {
                var input = new TemplateRequest(template.Id, template.Defaults, Section.Round(6),
                    Variant: template.Layouts[0].Variant, Origin: new Point2(137, -92), RotationRadians: 37 * Math.PI / 180,
                    Mirror: true, Reverse: true);
                var source = new GeometryBuilder().Build(input).Model!;
                var d = Inspect(Export(source));
                var m = Valid(Import(d, Select(d, "AXIS")));
                Near(source.Length, m.Length);
                Check(m.Segments.Count == source.Segments.Count, "Topology changed.");
                for (int i = 0; i < m.Segments.Count; i++)
                {
                    Near(source.Segments[i].SweepRadians, m.Segments[i].SweepRadians, 1e-10);
                    Near(source.Segments[i].Start.X, m.Segments[i].Start.X);
                    Near(source.Segments[i].End.Y, m.Segments[i].End.Y);
                }
            });
        }
        Run("DX-6 / no output above reader group limit", () =>
        {
            // Valid large circular chain plus construction lines: a text file can fit the
            // byte limit yet exceed the bounded parser's accounting of group pairs.
            var arcs = Enumerable.Range(0, 1800).Select(i =>
                (ChainElement)new Arc("s" + i, 100, Math.PI / 1800)).ToArray();
            var m = new GeometryBuilder().Build(new ChainRequest(arcs, Section.Round(6))).Model!;
            Check(m is not null, "The high-count geometry fixture is not valid.");
            var marks = Enumerable.Range(1, 14400).Select(i => new DxfLine(new(i, 0), new(i, 1))).ToArray();
            try { var d = Inspect(Export(m!, true, marks)); Check(d.IsReadable, "Writer exceeded parser limits."); }
            catch (ArgumentException) { /* A size rejection is explicit and leaves no unreadable file. */ }
        });
    }

    private static void ApplicationDataTests()
    {
        Run("DX-5 / 102 cannot supply missing LINE coordinates", () =>
            Invalid(ReadPath(FileBytes("0 LINE 8 PATH 102 {APP 10 0 20 0 11 30 21 0 102 }"))));
        Run("DX-5 / nested 102 data do not supply coordinates, owners, layers, handles", () =>
        {
            var d = Inspect(FileBytes(Line + " 5 A 102 {APP 10 999 8 OTHER 5 B 102 {ACAD_REACTORS " +
                "330 FF 102 } 67 1 410 Sheet 102 }"));
            Check(d.IsReadable && d.Entities.Single().Id == "H:A" && d.Entities.Single().ModelSpace,
                "Application group changed object identity or space.");
            Near(30, Valid(Import(d, Select(d, "PATH"))).Length);
        });
        foreach (string suffix in new[] { "102 }", "102 {APP", "102 {", "102 BAD", "102 {APP 102 {NESTED 102 }",
                     "102 {APP 0 CIRCLE 8 PATH 10 0 20 0 40 12 102 }" })
            Run("DX-5 / malformed 102 " + suffix, () =>
            {
                var d = Inspect(FileBytes(Line + " " + suffix));
                Check(!d.IsReadable && d.Diagnostics.Any(x => x.IsError && x.Code == "BC-015"),
                    "App data crossed a record or had unbalanced control groups.");
            });
    }

    private static void OwnerTests()
    {
        // Do not rely on writer's current handles or a fixed ordering of sections.
        const string tables = "0 SECTION 2 TABLES 0 TABLE 2 BLOCK_RECORD 5 4 70 3 " +
            "0 BLOCK_RECORD 5 5 330 4 2 *Model_Space " +
            "0 BLOCK_RECORD 5 6 330 4 2 *Paper_Space " +
            "0 BLOCK_RECORD 5 7 330 4 2 DETAIL 0 ENDTAB " +
            "0 TABLE 2 LAYER 5 8 70 1 0 LAYER 5 9 2 PATH 0 ENDTAB " +
            "0 TABLE 2 DIMSTYLE 5 A 70 1 0 DIMSTYLE 105 B 5 OPEN_ARROW 2 Standard 0 ENDTAB 0 ENDSEC";
        static DxfDocument Drawing(string record, string table = tables, bool after = false)
        {
            var data = Encoding.ASCII.GetString(FileBytes(record));
            var rawTable = string.Join("\n", table.Split(' ')) + "\n";
            return Inspect(Encoding.ASCII.GetBytes(after ? data.Replace("0\nEOF\n", rawTable + "0\nEOF\n")
                : data.Replace("0\nSECTION\n2\nENTITIES\n", rawTable + "0\nSECTION\n2\nENTITIES\n")));
        }
        foreach (bool after in new[] { false, true })
            Run("DX-1 / owner selects model and paper, tables first " + !after, () =>
            {
                var d = Drawing(Line + " 5 10 330 005 " + Line + " 5 11 330 6", after: after);
                Check(d.IsReadable && d.Entities.Count == 2 && d.Entities[0].ModelSpace && !d.Entities[1].ModelSpace,
                    "Owner not resolved to the correct space.");
                var pick = Select(d, "PATH");
                Near(30, Valid(Import(d, pick)).Length);
                Invalid(Import(d, pick with { EntityIds = ["H:11"] }));
            });
        Run("DX-1 / actual BLOCK_RECORD names, not hardcoded handles", () =>
        {
            string swapped = tables.Replace("5 5 330 4", "5 EF 330 4").Replace("5 6 330 4", "5 5 330 4");
            var d = Drawing(Line + " 330 ef " + Line + " 330 5", swapped);
            Check(d.IsReadable && d.ModelIds("PATH").Count == 1 && !d.Entities[1].ModelSpace,
                "Model space guessed from handle.");
        });
        Run("DX-1 / legacy no owner without block records", () =>
        {
            var d = Drawing(Line, "0 SECTION 2 TABLES 0 TABLE 2 LAYER 70 1 0 LAYER 2 PATH 0 ENDTAB 0 ENDSEC");
            Near(30, Valid(Import(d, Select(d, "PATH"))).Length);
        });
        Run("DX-1 / legacy layout definitions without ownership pointers", () =>
        {
            const string layouts = "0 SECTION 2 BLOCKS 0 BLOCK 2 $Model_Space 70 0 10 0 20 0 0 ENDBLK " +
                "0 BLOCK 2 $Paper_Space 70 0 10 0 20 0 0 ENDBLK 0 ENDSEC";
            var d = Drawing(Line, layouts);
            Check(d.IsReadable && d.Diagnostics.Count == 0, "Empty R12 layout blocks reported as unsupported.");
        });
        foreach (var owner in new[] { "330 6", "330 FF" })
            Run("DX-5 / conflicting BLOCK and BLOCK_RECORD " + owner, () =>
            {
                var d = Drawing(Line, tables + " 0 SECTION 2 BLOCKS 0 BLOCK 2 *Model_Space 70 0 10 0 20 0 " +
                    owner + " 0 ENDBLK 330 5 0 ENDSEC");
                Check(!d.IsReadable, "Wrong block owner was accepted.");
            });
        Run("DX-5 / conflicting ENDBLK owner", () =>
        {
            var d = Drawing(Line, tables + " 0 SECTION 2 BLOCKS 0 BLOCK 2 *Model_Space 70 0 10 0 20 0 " +
                "330 5 0 ENDBLK 330 6 0 ENDSEC");
            Check(!d.IsReadable, "Wrong end-block owner was accepted.");
        });
        Run("DX-5 / BLOCK_RECORD belongs to another table", () =>
            Check(!Drawing(Line + " 330 5", tables.Replace("5 5 330 4", "5 5 330 8")).IsReadable,
                "Invalid block table owner was accepted."));
        Run("DX-1 / owner metadata inside 102 is not authoritative", () =>
        {
            var d = Drawing(Line + " 330 5 102 {ACAD_REACTORS 330 6 102 }",
                tables.Replace("2 *Model_Space", "2 *Model_Space 102 {APP 2 *Paper_Space 5 9 102 }"));
            Near(30, Valid(Import(d, Select(d, "PATH"))).Length);
        });
        foreach (var suffix in new[] { "5 5", "5 006", "5 4", "5 9", "5 B", "330 6 67 0",
                     "330 6 410 Model", "330 5 67 1", "330 5 410 Layout1", "330 7", "330 F0", "330 5 330 6" })
            Run("DX-5 / invalid owner or global handle " + suffix, () =>
            {
                var d = Drawing(Line + " " + suffix);
                Check(!d.IsReadable && d.Diagnostics.Any(x => x.IsError && x.Code == "BC-015"),
                    "Handle collision or inconsistent owner was accepted.");
            });
        Run("DX-5 / paper-space owner on VERTEX cannot enter a model POLYLINE", () =>
        {
            var d = Drawing("0 POLYLINE 8 PATH 5 10 330 5 70 0 0 VERTEX 8 PATH 330 6 10 0 20 0 " +
                "0 VERTEX 8 PATH 330 5 10 20 20 0 0 SEQEND 8 PATH 330 10");
            Invalid(Import(d, new(["H:10"], Section.Round(6), DxfPathKind.Axis, true)));
        });
        Run("DX-1 / own AC1015 paper owner cannot enter the model", () =>
        {
            var bytes = Export(Geometry("GEO-T01"), false);
            var text = Encoding.ASCII.GetString(bytes);
            var paper = text.Replace("5\r\n100\r\n330\r\n5\r\n", "5\r\n100\r\n330\r\n6\r\n");
            Check(text != paper, "Could not locate model owner in fixture.");
            var d = Inspect(Encoding.ASCII.GetBytes(paper));
            Check(d.IsReadable && !d.Entities.Single().ModelSpace, "Paper owner selected as model.");
        });
    }

    private static void ContradictoryCurveTests()
    {
        foreach (var angles in new[] { "50 0 51 90", "50 0", "51 360" })
            Run("DX-5 / CIRCLE with ARC fields " + angles, () =>
                Invalid(ReadPath(FileBytes("0 CIRCLE 8 PATH 10 0 20 0 40 12 " + angles))));
        const string body = " 0 VERTEX 8 PATH 10 0 20 0 0 VERTEX 8 PATH 10 20 20 0 0 SEQEND 8 PATH";
        foreach (var count in new[] { "71 2", "72 3", "73 1", "74 2", "71 2 72 3" })
            Run("DX-5 / planar POLYLINE with mesh controls " + count, () =>
                Invalid(ReadPath(FileBytes("0 POLYLINE 8 PATH 70 0 " + count + body))));
        Run("DX-2 / ordinary legacy POLYLINE accepts explicit zero mesh defaults", () =>
            Near(20, Valid(ReadPath(FileBytes("0 POLYLINE 8 PATH 70 0 71 0 72 0 73 0 74 0" + body))).Length));
    }
}
