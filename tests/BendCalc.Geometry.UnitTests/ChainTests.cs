using BendCalc.Geometry;

namespace BendCalc.Geometry.UnitTests;

internal static partial class Program
{
    private static void ChainTests()
    {
        static ChainRequest Chain(params ChainElement[] list) => new(list, Section.Round(6));
        static ChainRequest Loop(double tail) => Chain(
            new Straight("a", 25), new Arc("b", 10, Math.PI), new Straight("c", 10),
            new Arc("d", 10, Math.PI / 2), new Straight("e", tail));

        Run("Tangent chain, clockwise inner radius, partial contribution", () =>
        {
            var input = Chain(new Straight("s", 5, Label: "Полка"), new Arc("a", 7, -Math.PI / 2,
                RadiusBasis.Inner, Included: false));
            var m = Valid(Builder.Build(input));
            Near(5 + 5 * Math.PI, m.Length, "total");
            Near(5, m.IncludedLength, "partial");
            Check(m.IsPartial && m.Segments[0].Label == "Полка", "Lost inclusion or label.");
            Near(15, m.Segments[^1].End.X, "x");
            Near(-10, m.Segments[^1].End.Y, "y");
            Near(13, m.LeftBoundary[1].Radius!.Value, "outside");
            Near(7, m.RightBoundary[1].Radius!.Value, "inside");
        });

        foreach (var (id, request) in Cases)
        {
            Run("Mirror and reverse / " + id, () =>
            {
                var m = Valid(Builder.Build(request));
                var mirror = Valid(Builder.Build(request with { Mirror = true }));
                var reverse = Valid(Builder.Build(request with { Reverse = true }));
                Near(m.Length, mirror.Length, "mirror length");
                Near(m.Length, reverse.Length, "reverse length");
                var first = m.Segments[0];
                for (int i = 0; i < m.Segments.Count; ++i)
                {
                    var s = m.Segments[i];
                    var reversed = reverse.Segments[^(i + 1)];
                    Check(s.Id == reversed.Id && s.Id == mirror.Segments[i].Id, "Unstable ID.");
                    Near(s.Start.X, reversed.End.X, "reversed x");
                    Near(s.Start.Y, reversed.End.Y, "reversed y");
                    Near(-s.SweepRadians, reversed.SweepRadians, "reversed turn", 1e-12);
                    Near(-s.SweepRadians, mirror.Segments[i].SweepRadians, "mirrored turn", 1e-12);
                    double c = Math.Cos(2 * first.StartHeadingRadians), r = Math.Sin(2 * first.StartHeadingRadians);
                    Near(s.End.X * c + s.End.Y * r, mirror.Segments[i].End.X, "mirrored x");
                    Near(s.End.X * r - s.End.Y * c, mirror.Segments[i].End.Y, "mirrored y");
                }
            });
        }

        Run("Rotated and translated straight has flat caps", () =>
        {
            var m = Valid(Builder.Build(Cases["GEO-T01"] with { Origin = new(50, -30), RotationRadians = Math.PI / 2 }));
            Near(47, m.MaterialBounds.MinX, "xmin");
            Near(-30, m.MaterialBounds.MinY, "ymin");
            Near(53, m.MaterialBounds.MaxX, "xmax");
            Near(90, m.MaterialBounds.MaxY, "ymax");
        });
        Run("Closed ring has no caps", () =>
        {
            var m = Valid(Builder.Build(Chain(new Arc("circle", 20, Math.Tau)) with { Closed = true }));
            Check(m.Closed && m.EndCaps.Count == 0 && m.Segments.Count == 1, "Unexpected ring topology.");
            Near(40 * Math.PI, m.Length, "circumference");
            Near(-23, m.MaterialBounds.MinX, "xmin");
            Near(43, m.MaterialBounds.MaxY, "ymax");
        });
        Run("Two adjacent semicircles may form a smooth seam", () =>
        {
            var m = Valid(Builder.Build(Chain(new Arc("first", 10, Math.PI),
                new Arc("second", 10, Math.PI)) with { Closed = true }));
            Near(20 * Math.PI, m.Length, "two halves");
        });
        Run("Almost full turn remains open", () =>
        {
            var m = Valid(Builder.Build(T("GEO-T09", new() { ["R"] = 20, ["phi"] = 359.9 })));
            Check(m.EndCaps.Count == 2 && !m.Closed, "Unrequested closure.");
        });
        Run("Reversed right turn extends over 180 degrees", () =>
        {
            var m = Valid(Builder.Build(Chain(new Arc("big", 23, -1.5 * Math.PI, RadiusBasis.Outer))));
            Near(-20, m.Segments[0].End.X, "x");
            Near(-20, m.Segments[0].End.Y, "y");
            Near(-43, m.MaterialBounds.MinY, "bottom");
        });
        Run("Disconnected seam", () => Invalid("BC-006", Builder.Build(Chain(
            new Straight("a", 10)) with { Closed = true })));
        Run("Duplicate ID", () => Invalid("BC-004", Builder.Build(Chain(
            new Straight("a", 5), new Straight("a", 5)))));
        Run("Empty chain", () => Invalid("BC-001", Builder.Build(Chain())));
        Run("Infinite length", () => Invalid("BC-002", Builder.Build(Chain(
            new Straight("a", double.PositiveInfinity)))));
        Run("Invalid turn", () => Invalid("BC-003", Builder.Build(Chain(new Arc("x", 12, 0)))));
        Run("Unknown radius basis", () => Invalid("BC-004", Builder.Build(Chain(
            new Arc("x", 12, 1, (RadiusBasis)100)))));
        Run("Open seam is not an implicit ring", () => Invalid("BC-007", Builder.Build(Chain(
            new Arc("a", 10, Math.PI), new Arc("b", 10, Math.PI)))));
        Run("Axis self-intersection", () => Invalid("BC-007", Builder.Build(Loop(20))));
        Run("Material overlaps without axis intersection", () => Invalid("BC-008", Builder.Build(Loop(8))));
        Run("Material and axis separated", () => Valid(Builder.Build(Loop(5))));
        Run("Overlapping same-circle arcs", () => Invalid("BC-007", Builder.Build(Chain(
            new Arc("first", 10, Math.PI * 1.5), new Arc("second", 10, Math.PI)))));
    }
}
