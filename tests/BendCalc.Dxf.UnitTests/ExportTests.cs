using System.Text;
using BendCalc.Geometry;

namespace BendCalc.Dxf.UnitTests;

internal static partial class Program
{
    private static GeometryModel Geometry(string id, bool mirror = false)
    {
        var info = TemplateCatalog.All.Single(t => t.Id == id);
        return new GeometryBuilder().Build(new TemplateRequest(id, info.Defaults, Section.Round(6),
            Variant: info.Layouts[0].Variant, Mirror: mirror)).Model!;
    }

    private static void ExportTests()
    {
        static void ExpectRejection(Func<byte[]> export)
        {
            try { export(); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Unchecked geometry exported.");
        }

        Run("DX-6 / contour separated from axis, no empty layers", () =>
        {
            var model = Geometry("GEO-T03");
            var output = Export(model);
            var file = Inspect(output);
            Check(file.Units == DxfUnit.Millimeters && file.Entities.Count == 17, "Wrong units or entity count.");
            Check(file.Entities.Count(e => e.Layer == "AXIS" && e.Kind == "ARC") == 2, "Axis arcs flattened.");
            Check(file.Entities.Count(e => e.Layer == "CONTOUR" && e.Kind == "ARC") == 4, "Contour arcs flattened.");
            Near(180 + 6 * Math.PI, Valid(Import(file, Select(file, "AXIS"))).Length);
            Check(!Encoding.ASCII.GetString(output).Contains("\nBEND\r", StringComparison.Ordinal), "Dummy bend layer.");
            Check(output.SequenceEqual(Export(model)), "Nondeterministic export.");
        });
        Run("DX-6 / clockwise major arc and marks", () =>
        {
            var m = Geometry("GEO-T09", true);
            var output = Export(m, false, [new(new(0, 2), new(11, 2))], [new(new(3, 1), new(3, 12))]);
            var file = Inspect(output);
            Check(file.Entities.Count == 3 && file.ModelIds("BEND").Count == 1 && file.ModelIds("AUX").Count == 1,
                "Wrong mark layers.");
            var restored = Valid(Import(file, Select(file, "AXIS")));
            Near(-1.5 * Math.PI, restored.Segments.Single().SweepRadians, 1e-10);
            Near(30 * Math.PI, restored.Length);
            Near(-20, restored.Segments[0].End.Y);
        });
        Run("DX-6 / CIRCLE survives export", () =>
        {
            var source = Valid(ReadPath(Fixture("DX-3"), "AXIS"));
            var document = Inspect(Export(source));
            Check(document.Entities.Count == 3 && document.Entities.All(e => e.Kind == "CIRCLE"),
                "Ring converted into polylines or extra caps.");
        });
        Run("DX-6 / flat pattern, bends and zone boundaries", () =>
        {
            var output = Flat(92 + 1.4 * Math.PI, 100, [36 + .7 * Math.PI], [36, 36 + 1.4 * Math.PI]);
            var file = Inspect(output);
            Check(file.Entities.Count == 7 && file.ModelIds("FLAT").Count == 4 &&
                file.ModelIds("BEND").Count == 1 && file.ModelIds("AUX").Count == 2, "Wrong flat layers.");
            var bend = Valid(Import(file, Select(file, "BEND")));
            Near(100, bend.Length);
            Near(36 + .7 * Math.PI, bend.Segments[0].Start.X);
        });
        Run("DX-6 / invalid stations, dimensions and marks", () =>
        {
            ExpectRejection(() => Flat(-2, 10, []));
            ExpectRejection(() => Flat(100, double.PositiveInfinity, []));
            ExpectRejection(() => Flat(100, 10, [17, 10]));
            ExpectRejection(() => Flat(100, 10, [17, 17]));
            ExpectRejection(() => Flat(100, 10, [100]));
            ExpectRejection(() => Flat(100, 10, [0]));
            ExpectRejection(() => Flat(100, 10, [40], [20, double.NaN]));
            ExpectRejection(() => Export(Geometry("GEO-T03"), true, [new(default, default)]));
        });
        Run("DX-6 / no unmarked partial or tampered geometry", () =>
        {
            var m = Geometry("GEO-T03");
            ExpectRejection(() => Export(m with { IsPartial = true }));
            ExpectRejection(() => Export(m with { Length = m.Length + 1 }));
            ExpectRejection(() => Export(m with { LeftBoundary = [] }));
        });
        Run("DX-6 / sub-millimetre positional tolerance cannot mask angular drift", () =>
        {
            var m = Geometry("GEO-T03");
            var axis = m.Segments.ToArray();
            axis[1] = axis[1] with { Center = axis[1].Center!.Value + new Point2(8e-9, 0) };
            ExpectRejection(() => Export(m with { Segments = axis }));
        });
    }

    private static void EmitForExternalReader()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "external-reader");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "T03.dxf"), Export(Geometry("GEO-T03")));
        File.WriteAllBytes(Path.Combine(root, "T09.dxf"), Export(Geometry("GEO-T09", true)));
        File.WriteAllBytes(Path.Combine(root, "SHEET.dxf"), Flat(92 + 1.4 * Math.PI, 100,
            [36 + .7 * Math.PI], [36, 36 + 1.4 * Math.PI]));
        Console.WriteLine($"External-reader inputs: {root}");
    }
}
