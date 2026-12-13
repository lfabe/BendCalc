using BendCalc.Geometry;

namespace BendCalc.Dxf;

public static partial class DxfExchange
{
    /// <summary>Export a checked axis and optional material boundary. No files are written or overwritten.</summary>
    public static byte[] Export(GeometryModel model, bool includeContour = true,
        IReadOnlyList<DxfLine>? bendLines = null, IReadOnlyList<DxfLine>? auxiliaryLines = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateModel(model);
        var output = new DrawingWriter();
        foreach (var s in model.Segments) output.Add("AXIS", s);
        if (includeContour)
        {
            foreach (var s in model.LeftBoundary) output.Add("CONTOUR", s);
            foreach (var s in model.RightBoundary) output.Add("CONTOUR", s);
            foreach (var s in model.EndCaps) output.Add("CONTOUR", s);
        }
        foreach (var line in bendLines ?? []) output.Add("BEND", line);
        foreach (var line in auxiliaryLines ?? []) output.Add("AUX", line);
        return output.Finish();
    }

    /// <summary>
    /// Export an already calculated flat strip (mm). Stations are distances from its left end.
    /// This adapter does not select a bend allowance, K factor or machine process.
    /// </summary>
    public static byte[] ExportFlatPattern(double lengthMm, double widthMm,
        IReadOnlyList<double> bendStationsMm, IReadOnlyList<double>? auxiliaryStationsMm = null)
    {
        ArgumentNullException.ThrowIfNull(bendStationsMm);
        if (!double.IsFinite(lengthMm) || lengthMm <= 0) throw new ArgumentOutOfRangeException(nameof(lengthMm));
        if (!double.IsFinite(widthMm) || widthMm <= 0) throw new ArgumentOutOfRangeException(nameof(widthMm));
        var output = new DrawingWriter();
        Point2[] corners = [default, new(lengthMm, 0), new(lengthMm, widthMm), new(0, widthMm)];
        for (int i = 0; i < corners.Length; ++i)
            output.Add("FLAT", new DxfLine(corners[i], corners[(i + 1) % corners.Length]));
        Marks("BEND", bendStationsMm);
        Marks("AUX", auxiliaryStationsMm ?? []);
        return output.Finish();

        void Marks(string layer, IReadOnlyList<double> positions)
        {
            double previous = 0;
            foreach (double x in positions)
            {
                if (!double.IsFinite(x) || x <= previous || x >= lengthMm)
                    throw new ArgumentException("Линии должны идти по возрастанию строго внутри полосы.", layer);
                output.Add(layer, new DxfLine(new(x, 0), new(x, widthMm)));
                previous = x;
            }
        }
    }

    private static void ValidateModel(GeometryModel source)
    {
        if (source.IsPartial || source.Segments is null || source.Segments.Count is 0 or > GeometryBuilder.MaxElements ||
            source.Segments.Any(s => s is null || !s.Included) || source.HalfWidth <= 0 || !double.IsFinite(source.HalfWidth))
            throw new ArgumentException("Нужна полная проверенная геометрия.", nameof(source));

        var first = source.Segments[0];
        var input = new ChainRequest(source.Segments.Select<Segment, ChainElement>(s =>
            s.IsArc ? new Arc(s.Id, s.Radius ?? double.NaN, s.SweepRadians) : new Straight(s.Id, s.Length)).ToArray(),
            Section.Round(2 * source.HalfWidth), first.Start, first.StartHeadingRadians, Closed: source.Closed);
        var actual = new GeometryBuilder().Build(input);
        var tolerance = new Tolerances();
        if (actual.Model is not { } m || !Near(source.Length, m.Length) ||
            !Near(source.StraightLength, m.StraightLength) || !Near(source.ArcLength, m.ArcLength) ||
            !Near(source.IncludedLength, m.Length) || !Match(source.Segments, m.Segments) ||
            !Match(source.LeftBoundary, m.LeftBoundary) || !Match(source.RightBoundary, m.RightBoundary) ||
            !Match(source.EndCaps, m.EndCaps))
            throw new ArgumentException("Контрольное построение не подтверждает экспортируемую геометрию.", nameof(source));

        bool Near(double a, double b) => Math.Abs(a - b) <= tolerance.PositionMm;
        bool Match(IReadOnlyList<Segment>? a, IReadOnlyList<Segment> b)
        {
            if (a is null || a.Count != b.Count) return false;
            for (int i = 0; i < b.Count; ++i)
            {
                var original = a[i];
                var restored = b[i];
                if (original is null || original.IsArc != restored.IsArc ||
                    original.Radius.HasValue != restored.Radius.HasValue || !original.Included ||
                    !Near(original.Length, restored.Length) || !Near(original.Radius ?? 0, restored.Radius ?? 0) ||
                    !double.IsFinite(original.SweepRadians) ||
                    Math.Abs(original.SweepRadians - restored.SweepRadians) > tolerance.AngleRadians ||
                    !(PathOrder.Distance(original.Start, restored.Start) <= tolerance.PositionMm) ||
                    !(PathOrder.Distance(original.End, restored.End) <= tolerance.PositionMm) ||
                    (original.Center is Point2 c && !(PathOrder.Distance(c, restored.Center!.Value) <= tolerance.PositionMm)))
                    return false;
            }
            return true;
        }
    }
}
