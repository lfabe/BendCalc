using System.Text;
using BendCalc.Geometry;

namespace BendCalc.Dxf.UnitTests;

internal static partial class Program
{
    private static void CurveTests()
    {
        foreach (string layer in new[] { "LIGHT", "OLD", "REVERSE", "OPEN" })
        {
            Run("DX-2 / " + layer, () =>
            {
                var result = ReadPath(Fixture("DX-2"), layer);
                var m = Valid(result);
                bool open = layer == "OPEN";
                Check(result.Closed == !open, "Lost closure status in the directed trace.");
                Check(m.Closed != open && m.Segments.Count == (open ? 3 : 4), "Wrong closure.");
                Near(60 + (open ? 10 : 20) * Math.PI, m.Length);
                Near(open ? 40 : 50, m.AxisBounds.Width);
                Near(20, m.AxisBounds.Height);
                Check(m.Segments.Where(s => s.IsArc).All(s =>
                    Math.Sign(s.SweepRadians) == (layer == "REVERSE" ? -1 : 1)), "Lost bulge sign.");
                Check(result.Trace.Select(t => t.SegmentId).Distinct().Count() == m.Segments.Count, "Unstable vertex IDs.");
            });
        }

        Run("DX-2 / major negative arc", () =>
        {
            var m = Valid(ReadPath(FileBytes("0 LWPOLYLINE 8 PATH 90 2 70 0 10 0 20 0 42 -2.414213562373095 10 10 20 10")));
            Near(-1.5 * Math.PI, m.Segments[0].SweepRadians, 1e-10);
            Near(15 * Math.PI, m.Length);
            Near(10, m.Segments[0].End.X);
            Near(10, m.Segments[0].End.Y);
        });
        Run("DX-2 / reflected negative bulge in classic polyline", () =>
        {
            var m = Valid(ReadPath(FileBytes("0 POLYLINE 8 PATH 70 0 30 -3 210 0 220 0 230 -1 " +
                "0 VERTEX 8 PATH 10 0 20 0 42 -1 0 VERTEX 8 PATH 10 20 20 0 0 SEQEND 8 PATH")));
            Near(Math.PI, m.Segments[0].SweepRadians, 1e-10);
            Near(-20, m.Segments[0].End.X);
            Near(10, m.AxisBounds.MaxY);
        });

        Run("DX-3 / circle from axis and two boundaries", () =>
        {
            var d = Inspect(Fixture("DX-3"));
            foreach (var (layer, kind) in new[] { ("AXIS", DxfPathKind.Axis), ("INNER", DxfPathKind.LeftBoundary),
                        ("OUTER", DxfPathKind.RightBoundary) })
            {
                var m = Valid(Import(d, Select(d, layer, kind)));
                Near(24 * Math.PI, m.Length);
                Near(12, m.Segments.Single().Radius!.Value);
                Near(0, m.Segments.Single().Center!.Value.X);
                Check(m.Closed && m.EndCaps.Count == 0, "Circle not closed.");
            }
            Invalid(Import(d, Select(d, "INNER", (DxfPathKind)400)));
        });
        Run("DX-3 / selected boundary on a mixed-turn path", () =>
        {
            var data = FileBytes("0 LINE 8 PATH 10 0 20 3 11 20 21 3 " +
                "0 ARC 8 PATH 10 20 20 6 40 3 50 270 51 0 " +
                "0 LINE 8 PATH 10 23 20 6 11 23 21 26 " +
                "0 ARC 8 PATH 10 -34 20 26 40 11 50 0 51 90 210 0 220 0 230 -1 " +
                "0 LINE 8 PATH 10 34 20 37 11 50 21 37");
            var d = Inspect(data);
            var m = Valid(Import(d, Select(d, "PATH", DxfPathKind.LeftBoundary)));
            Near(56 + 7 * Math.PI, m.Length);
            Near(6, m.Segments[1].Radius!.Value);
            Near(8, m.Segments[3].Radius!.Value);
            Near(0, m.Segments[0].Start.Y);
            Near(34, m.Segments[^1].End.Y);
        });
    }

    private static void MalformedTests()
    {
        static void Fatal(byte[] data)
        {
            var document = Inspect(data);
            Check(!document.IsReadable && document.Diagnostics.Any(d => d.Code == "BC-015" && d.IsError),
                "Malformed file accepted.");
            Invalid(Import(document, new DxfSelection(["x"], Section.Round(6), DxfPathKind.Axis, true)));
        }
        Run("DX-5 / broken BLOCK", () => Fatal(Fixture("DX-5-malformed")));
        Run("DX-5 / binary header", () => Fatal("AutoCAD Binary DXF\r\n\u001a\0"u8.ToArray()));
        Run("DX-5 / missing EOF", () => Fatal(FileBytes(Line)[..^6]));
        Run("DX-5 / data after EOF", () => Fatal([.. FileBytes(Line), .. "0\nLINE\n"u8.ToArray()]));
        Run("DX-5 / duplicate ENTITIES", () => Fatal(Encoding.ASCII.GetBytes(
            "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n")));
        Run("DX-5 / orphan POLYLINE vertices", () => Fatal(FileBytes(
            "0 POLYLINE 8 PATH 70 0 0 VERTEX 8 PATH 10 0 20 0 0 VERTEX 8 PATH 10 10 20 0")));
        Run("DX-5 / duplicate handles", () => Fatal(FileBytes(Line + " 5 A " + Line + " 5 A")));
        Run("DX-5 / file limit", () => Fatal(new byte[8 * 1024 * 1024 + 1]));
        Run("DX-5 / line limit", () => Fatal(FileBytes("0 LINE 8 " + new string('X', 4097) + " 10 0 20 0 11 30 21 0")));
        foreach (var (reason, record) in new[]
        {
            ("NaN", "0 LINE 8 PATH 10 NaN 20 0 11 30 21 0"),
            ("overflow", "0 LINE 8 PATH 10 1e999 20 0 11 30 21 0"),
            ("duplicate position", Line + " 10 3"),
            ("tilted normal", "0 ARC 8 PATH 10 0 20 0 40 12 50 0 51 90 210 1 220 0 230 0"),
            ("degenerate extrusion", Line + " 210 0 220 0 230 0"),
            ("3D line", Line + " 31 10"),
            ("width", "0 LWPOLYLINE 8 PATH 90 2 43 1 10 0 20 0 10 20 20 0"),
            ("vertex count", "0 LWPOLYLINE 8 PATH 90 3 10 0 20 0 10 20 20 0"),
            ("curve fit", "0 POLYLINE 8 PATH 70 4 0 VERTEX 8 PATH 10 0 20 0 0 VERTEX 8 PATH 10 5 20 0 0 SEQEND 8 PATH"),
            ("3D vertex", "0 POLYLINE 8 PATH 70 0 0 VERTEX 8 PATH 10 0 20 0 70 32 0 VERTEX 8 PATH 10 5 20 0 0 SEQEND 8 PATH"),
            ("zero chord", "0 LWPOLYLINE 8 PATH 90 2 10 0 20 0 42 1 10 0 20 0"),
            ("full ARC is not CIRCLE", "0 ARC 8 PATH 10 0 20 0 40 6 50 0 51 360")
        })
            Run("DX-5 / " + reason, () => Invalid(ReadPath(FileBytes(record))));
    }
}
