namespace BendCalc.Geometry.UnitTests;

internal static partial class Program
{
    private static CoordinateRequest Half(double y = -56) => new(
        [
            new("leg", CoordinateKind.Line, new(0, y), Label: "Опора"),
            new("turn", CoordinateKind.Fillet, RadiusMm: 6),
            new("bridge", CoordinateKind.Line, new(46, y))
        ], Section.Round(6), new(0, 0), Symmetry: new(new(46, 0), Math.PI / 2));

    private static void CoordinateTests()
    {
        CoordinateReviewTests();
        // Expected values are deduced from the drawing cases in TEST_STRATEGY,
        // not from a template, projection or the solver under test.
        static GeometryOutcome Solve(CoordinateRequest request) => CoordinateSolver.Solve(request);
        static CoordinateRequest Path(params CoordinateStep[] steps) => new(steps, Section.Round(6), new(0, 0));
        static CoordinateRequest To(Point2 end, double? heading = 0, double? r = null,
            double? sweep = null, ArcBranch? branch = null) =>
            Path(new CoordinateStep("bend", CoordinateKind.Arc, end, RadiusMm: r,
                SweepRadians: sweep, Branch: branch)) with { HeadingRadians = heading };

        Run("F03 / directed endpoint constraints", () =>
        {
            var request = Path(new("lead", CoordinateKind.Line, new(30, 0)),
                new("bend", CoordinateKind.Arc, new(36, 6)),
                new("tail", CoordinateKind.Line, new(36, 16)));
            var m = Valid(Solve(request));
            Near(40 + 3 * Math.PI, m.Length, "developed length");
            Near(30, m.Segments[1].Center!.Value.X, "bend center X");
            Near(6, m.Segments[1].Center!.Value.Y, "bend center Y");
            Near(6, m.Segments[1].End.Y, "outgoing contact");
            Near(Math.PI / 2, m.Segments[1].SweepRadians, "bend sweep", 1e-10);
            Invalid("BC-006", Solve(request with { HeadingRadians = Math.PI }));
        });
        foreach (var (x, y, turns) in new[] { (10, 10, 1), (-10, 10, 3), (10, -10, -1),
                     (-10, -10, -3), (0, 20, 2), (0, -20, -2) })
            Run($"F03 / known tangent + Q({x},{y})", () =>
            {
                var s = Valid(Solve(To(new(x, y)))).Segments.Single();
                Near(10, s.Radius!.Value, "radius");
                Near(turns * Math.PI / 2, s.SweepRadians, "directed sweep", 1e-10);
                Near(x, s.End.X, "end X"); Near(y, s.End.Y, "end Y");
                Near(10 * Math.Sign(turns), s.Center!.Value.Y, "center Y");
            });

        Run("F03 / no finite radius on tangent", () => Invalid("BC-004", Solve(To(new(10, 0)))));
        Run("F03 / no unstable near-collinear root", () => Invalid("BC-004", Solve(To(new(10, 1e-13)))));
        Run("F03 / two points alone insufficient", () => Invalid("BC-001", Solve(To(new(12, 0), null))));
        Run("F03 / no implicit minor or center side", () => Invalid("BC-004", Solve(To(new(12, 0), null, 10))));
        Run("F03 / impossible chord", () => Invalid("BC-004", Solve(To(new(21, 0), null, 10, branch: ArcBranch.ClockwiseMinor))));
        foreach (var (branch, cy, sign, major) in new[]
        {
            (ArcBranch.CounterclockwiseMinor, 8, 1, false),
            (ArcBranch.CounterclockwiseMajor, -8, 1, true),
            (ArcBranch.ClockwiseMinor, -8, -1, false),
            (ArcBranch.ClockwiseMajor, 8, -1, true)
        })
            Run("F03 / explicit chord branch " + branch, () =>
            {
                var s = Valid(Solve(To(new(12, 0), null, 10, branch: branch))).Segments.Single();
                Near(6, s.Center!.Value.X, "center X");
                Near(cy, s.Center!.Value.Y, "center Y");
                double minor = 2 * Math.Atan(3d / 4);
                Near(sign * (major ? Math.Tau - minor : minor), s.SweepRadians, "sweep", 1e-10);
            });
        Run("F03 / chord and signed sweep", () =>
        {
            var s = Valid(Solve(To(new(10, -10), null, sweep: -Math.PI / 2))).Segments.Single();
            Near(10, s.Radius!.Value, "radius");
            Near(-10, s.Center!.Value.Y, "center Y");
            Near(0, s.StartHeadingRadians, "derived heading", 1e-10);
        });
        Run("F03 / redundant arc constraints only validate", () =>
        {
            Valid(Solve(To(new(10, 10), 0, 10, Math.PI / 2, ArcBranch.CounterclockwiseMinor)));
            Invalid("BC-004", Solve(To(new(10, 10), 0, 11)));
            Invalid("BC-004", Solve(To(new(10, 10), 0, sweep: Math.PI)));
            Invalid("BC-004", Solve(To(new(10, 10), 0, branch: ArcBranch.CounterclockwiseMajor)));
        });
        Run("F03 / no tangent and no chord", () =>
            Invalid("BC-001", Solve(Path(new CoordinateStep("turn", CoordinateKind.Arc, RadiusMm: 10, SweepRadians: 1)))));
        Run("F03 / zero length or contradictory driving dimension", () =>
        {
            Invalid("BC-002", Solve(Path(new CoordinateStep("p", CoordinateKind.Line, new(0, 0)))));
            Invalid("BC-004", Solve(Path(new CoordinateStep("p", CoordinateKind.Line, new(12, 0), 13))));
            Invalid("BC-001", Solve(Path(new CoordinateStep("p", CoordinateKind.Line, LengthMm: 10))));
        });
        Run("F03 / regular mixed chain via same constraints", () =>
        {
            var m = Valid(Solve(Path(new("lead", CoordinateKind.Line, LengthMm: 30),
                new("arc", CoordinateKind.Arc, RadiusMm: 3, SweepRadians: Math.PI / 2, Basis: RadiusBasis.Inner),
                new("tail", CoordinateKind.Line, new(36, 16), 10)) with { HeadingRadians = 0 }));
            Near(40 + 3 * Math.PI, m.Length, "line + arc + coordinate");
        });
        foreach (double y in new[] { -56d, -60d })
            Run($"F03 / symmetric leg: Y={y}", () =>
            {
                var r = Half(y) with { Pins = [new("mirror/leg", X: 92, Y: 0, HeadingRadians: Math.PI / 2)] };
                var m = Valid(Solve(r));
                Near((y == -56 ? 180 : 188) + 6 * Math.PI, m.Length, "two tangencies");
                Check(m.Segments.Count == 6, "Lost symmetry seam or inserted a connector.");
                Near(46, m.Segments[2].End.X, "seam X");
                Near(y, m.Segments[3].Start.Y, "seam Y");
                Near(92, m.Segments[^1].End.X, "right leg");
                Near(6, m.Segments[1].Center!.Value.X, "left center");
                Near(86, m.Segments[4].Center!.Value.X, "right center");
                Near(Math.PI / 2, m.Segments[4].SweepRadians, "reflected traversal", 1e-10);
                Check(m.Segments[^1].Label == "Опора", "Lost mirrored label.");
                var reversed = Valid(Solve(r with { Reverse = true }));
                Near(m.Length, reversed.Length, "reverse length");
                Check(reversed.Segments[0].Id == "mirror/leg", "Pin moved to the other leg.");
                Near(-Math.PI / 2, reversed.Segments[1].SweepRadians, "reversed arc", 1e-10);
            });
        Run("F03 / fixed incompatible mirrored x=93", () =>
        {
            var result = Solve(Half() with { Pins = [new("mirror/leg", X: 93)] });
            Invalid("BC-004", result);
            Check(result.Diagnostics.Single().Target.Contains("mirror/leg", StringComparison.Ordinal),
                "Missing offending mirrored ID.");
        });
        Run("F03 / stale and empty bindings", () =>
        {
            Invalid("BC-004", Solve(Half() with { Pins = [new("deleted", X: 3)] }));
            Invalid("BC-001", Solve(Half() with { Pins = [new("leg")] }));
        });
        Run("F03 / mirror does not imply a join", () =>
        {
            var m = Valid(Solve(Half() with { Symmetry = new(new(46, 0), Math.PI / 2, false) }));
            Check(m.Segments.Count == 3 && m.Segments[0].Id == "leg", "Standalone mirror changed order.");
            Near(92, m.Segments[0].Start.X, "reflected start");
            Near(-Math.PI / 2, m.Segments[1].SweepRadians, "reflected q", 1e-10);
        });
        Run("F03 / arbitrary axis through a translated origin", () =>
        {
            // Across y=x+2, (5,4) → (2,7); (9,4) → (2,11).
            var input = Path(new CoordinateStep("s", CoordinateKind.Line, new(9, 4))) with
            {
                Origin = new(5, 4), Symmetry = new(new(0, 2), Math.PI / 4, false)
            };
            var s = Valid(Solve(input)).Segments.Single();
            Near(2, s.Start.X, "start X"); Near(7, s.Start.Y, "start Y");
            Near(2, s.End.X, "end X"); Near(11, s.End.Y, "end Y");
        });
        Run("F03 / no snapping or hidden bridging at a mirror seam", () =>
        {
            Invalid("BC-006", Solve(Half() with { Symmetry = new(new(47, 0), Math.PI / 2) }));
            Invalid("BC-006", Solve(Half() with { Symmetry = new(new(46, -56), Math.PI / 4) }));
        });
        Run("F03 / partial markers survive reflected traversal", () =>
        {
            var half = Half();
            var changed = half.Steps.ToArray();
            changed[0] = changed[0] with { Included = false };
            var m = Valid(Solve(half with { Steps = changed }));
            Check(m.IsPartial && !m.Segments[^1].Included, "Exclusion lost.");
            Near(80 + 6 * Math.PI, m.IncludedLength, "partial length");
        });

        static CoordinateRequest DoubleFillet(double gap) => Path(
            new("A", CoordinateKind.Line, new(20, 0)),
            new("R1", CoordinateKind.Fillet, RadiusMm: 3, Basis: RadiusBasis.Inner),
            new("B", CoordinateKind.Line, new(20, gap)),
            new("R2", CoordinateKind.Fillet, RadiusMm: 13, Basis: RadiusBasis.Outer),
            new("C", CoordinateKind.Line, new(44, gap)));
        Run("F03 / two fillets share and consume the same leg", () =>
        {
            var m = Valid(Solve(DoubleFillet(24)));
            Near(36 + 8 * Math.PI, m.Length, "shared edge");
            Near(8, m.Segments[2].Length, "residual straight");
            Near(-Math.PI / 2, m.Segments[3].SweepRadians, "second turn", 1e-10);
            Near(44, m.Segments[^1].End.X, "end X");
            Near(24, m.Segments[^1].End.Y, "end Y");
            Invalid("BC-005", Solve(DoubleFillet(16)));
            Invalid("BC-005", Solve(DoubleFillet(15)));
        });
        Run("F03 / unsupported or redundant fillet geometry", () =>
        {
            foreach (double last in new[] { 0d, 30d })
                Invalid("BC-003", Solve(Path(new("a", CoordinateKind.Line, new(20, 0)),
                    new("b", CoordinateKind.Fillet, RadiusMm: 6), new("c", CoordinateKind.Line, new(last, 0)))));
            Invalid("BC-001", Solve(Path(new("a", CoordinateKind.Line, new(20, 0)),
                new("b", CoordinateKind.Fillet, RadiusMm: 6))));
        });
        Run("F03 / explicit closed smooth pair", () =>
        {
            var req = Path(new("a", CoordinateKind.Arc, new(0, 20)), new("b", CoordinateKind.Arc, new(0, 0)))
                with { HeadingRadians = 0, Closed = true };
            var m = Valid(Solve(req));
            Near(20 * Math.PI, m.Length, "closed length");
            Check(m.Closed && m.EndCaps.Count == 0, "Unexpected seam caps.");
            Invalid("BC-007", Solve(req with { Closed = false }));
        });
        Run("F03 / single circle requires explicit full turn", () =>
        {
            var req = Path(new CoordinateStep("ring", CoordinateKind.Arc, RadiusMm: 12, SweepRadians: -Math.Tau))
                with { HeadingRadians = 0, Closed = true };
            Near(24 * Math.PI, Valid(Solve(req)).Length, "circle");
            Invalid("BC-003", Solve(req with { Closed = false }));
        });
        Run("F03 / malformed fields do not leak a model", () =>
        {
            Invalid("BC-002", Solve(Half() with { Origin = new(double.NaN, 0) }));
            Invalid("BC-003", Solve(Half() with { HeadingRadians = double.PositiveInfinity }));
            Invalid("BC-004", Solve(Path(new CoordinateStep("a", (CoordinateKind)980, new(30, 0)))));
            Invalid("BC-004", Solve(Path(new("a", CoordinateKind.Line, new(20, 0)),
                new("a", CoordinateKind.Line, new(25, 0)))));
            Invalid("BC-004", Solve(Half() with { Steps =
                [new("a", CoordinateKind.Line, new(46, 0)), new("mirror/a", CoordinateKind.Line, new(80, 0))] }));
        });
        Run("F03 / position tolerance applies to the whole pinned point", () =>
        {
            Invalid("BC-004", Solve(Half() with { Pins = [new("mirror/leg", X: 92 + 8e-9, Y: 8e-9)] }));
            Valid(Solve(Half() with { Pins = [new("mirror/leg", X: 92 + 5e-9, Y: 5e-9)] }));
        });
        Run("F03 / full turn cannot imply a chord branch", () =>
        {
            var ring = new CoordinateStep("ring", CoordinateKind.Arc, RadiusMm: 12, SweepRadians: Math.Tau,
                Branch: ArcBranch.CounterclockwiseMajor);
            Invalid("BC-004", Solve(Path(ring) with { HeadingRadians = 0, Closed = true }));
        });
        Run("F03 / independent polar-coordinate oracles", () =>
        {
            Point2 center = new(141.75, -82.5);
            foreach (double radius in new[] { 6d, 50, 500 })
            foreach (double phase in new[] { -2.85, -.65, 0, 1.25 })
            foreach (int direction in new[] { -1, 1 })
            foreach (double degrees in new[] { 15d, 90, 179.9, 180, 215, 315 })
            {
                Point2 Polar(double a) => center + new Point2(Math.Cos(a), Math.Sin(a)) * radius;
                double q = direction * degrees * Math.PI / 180;
                var r = To(Polar(phase + q), phase + direction * Math.PI / 2) with { Origin = Polar(phase) };
                var arc = Valid(Solve(r)).Segments.Single();
                Near(center.X, arc.Center!.Value.X, "center X", 1e-8);
                Near(center.Y, arc.Center!.Value.Y, "center Y", 1e-8);
                Near(radius * Math.Abs(q), arc.Length, "arc length", 1e-8);
                Near(q, arc.SweepRadians, "signed angle", 1e-10);
            }
        });
        Run("F03 / off-axis symmetry preserves length and transforms both ends", () =>
        {
            // Rotate and translate the fixed half without using the solver's direction transforms.
            foreach (double a in new[] { -1.1, .3, 1.2, 2.5 })
            {
                var top = new Point2(120, -85);
                Point2 Move(Point2 p) => top + new Point2(Math.Cos(a) * p.X - Math.Sin(a) * p.Y,
                    Math.Sin(a) * p.X + Math.Cos(a) * p.Y);
                var half = Half(-60);
                var moved = half with
                {
                    Origin = top,
                    Steps = half.Steps.Select(s => s.End is Point2 e ? s with { End = Move(e) } : s).ToArray(),
                    Symmetry = new(Move(new(46, 0)), a + Math.PI / 2)
                };
                var m = Valid(Solve(moved));
                Near(188 + 6 * Math.PI, m.Length, "rotated length");
                Near(Move(new(92, 0)).X, m.Segments[^1].End.X, "rotated X");
                Near(Move(new(92, 0)).Y, m.Segments[^1].End.Y, "rotated Y");
            }
        });
        Run("F03 / explicit tolerances and complexity limits", () =>
        {
            Invalid("BC-002", CoordinateSolver.Solve(Half(), new(0, 1e-10)));
            Invalid("BC-003", CoordinateSolver.Solve(Half(), new(1e-8, Math.PI)));
            var steps = Enumerable.Range(0, GeometryBuilder.MaxElements / 2 + 1).Select(i =>
                new CoordinateStep("s" + i, CoordinateKind.Line, new(i + 1, 0))).ToArray();
            Invalid("BC-004", Solve(Half() with { Steps = steps }));
        });
    }

    private static void CoordinateReviewTests()
    {
        static GeometryOutcome ArcTo(Point2 end, double? heading, double r, double? sweep, ArcBranch branch,
            Point2 origin = default) => CoordinateSolver.Solve(new([
                new("a", CoordinateKind.Arc, end, RadiusMm: r, SweepRadians: sweep, Branch: branch)
            ], Section.Round(1), origin, heading));

        Run("F03 review / exact rotated diameter is not a major arc", () =>
        {
            var q = new Point2(-2, 1);
            double heading = Math.Atan2(2, 1), radius = Math.Sqrt(5) / 2;
            var m = Valid(ArcTo(q, heading, radius, Math.PI, ArcBranch.CounterclockwiseMinor));
            Check(m.Segments[0].SweepRadians == Math.PI, "Did not retain the specified half turn.");
            Invalid("BC-004", ArcTo(q, heading, radius, Math.PI, ArcBranch.CounterclockwiseMajor));
        });
        foreach (var sign in new[] { 1, -1 })
            Run($"F03 review / 1600 exact rotated diameters, direction {sign}", () =>
            {
                var minor = sign > 0 ? ArcBranch.CounterclockwiseMinor : ArcBranch.ClockwiseMinor;
                var major = sign > 0 ? ArcBranch.CounterclockwiseMajor : ArcBranch.ClockwiseMajor;
                var origin = new Point2(137, -92);
                int expectedAccepted = 0, wrongMajor = 0, nonCanonical = 0, derivedErrors = 0;
                for (int x = 1; x <= 40; x++)
                for (int y = 1; y <= 40; y++)
                {
                    var end = origin + new Point2(-sign * y, sign * x);
                    double heading = Math.Atan2(y, x), radius = double.Hypot(x, y) / 2;
                    var result = ArcTo(end, heading, radius, sign * Math.PI, minor, origin);
                    if (result.IsValid) expectedAccepted++;
                    if (result.Model?.Segments[0].SweepRadians != sign * Math.PI) nonCanonical++;
                    if (ArcTo(end, heading, radius, sign * Math.PI, major, origin).IsValid) wrongMajor++;
                    if (ArcTo(end, heading, radius, null, minor, origin).Model?.Segments[0].SweepRadians != sign * Math.PI
                        || ArcTo(end, heading, radius, null, major, origin).IsValid) derivedErrors++;
                }
                Check(expectedAccepted == 1600 && wrongMajor == 0 && nonCanonical == 0 && derivedErrors == 0,
                    $"Minor: {expectedAccepted}; major: {wrongMajor}; non-canonical: {nonCanonical}; implicit: {derivedErrors}.");
            });
        Run("F03 review / perpendicular input independently identifies a diameter", () =>
        {
            var q = new Point2(-2, 1);
            double heading = Math.Atan2(2, 1), radius = double.Hypot(1, 2) / 2;
            var s = Valid(ArcTo(q, heading, radius, null, ArcBranch.CounterclockwiseMinor)).Segments[0];
            Check(s.SweepRadians == Math.PI, "Exact perpendicular was not a half turn.");
            Invalid("BC-004", ArcTo(q, heading, radius, null, ArcBranch.CounterclockwiseMajor));
            Invalid("BC-004", ArcTo(q, null, radius, null, ArcBranch.CounterclockwiseMajor));
        });
        Run("F03 review / unresolved side must not depend on floating dot sign", () =>
        {
            double tilted = Math.BitIncrement(Math.Atan2(2, 1));
            foreach (var b in new[] { ArcBranch.CounterclockwiseMinor, ArcBranch.CounterclockwiseMajor })
            {
                Invalid("BC-004", ArcTo(new(-2, 1), tilted, double.Hypot(1, 2) / 2, null, b));
                Invalid("BC-004", ArcTo(new(Math.BitDecrement(20d), 0), null, 10, null, b));
            }
        });
        Run("F03 review / distinct near-half arcs keep their physical side", () =>
        {
            foreach (double q in new[] { Math.PI - 5e-11, Math.PI + 5e-11, -Math.PI + 5e-11, -Math.PI - 5e-11 })
            {
                double radius = 20;
                var p = new Point2(radius * Math.Sin(Math.Abs(q)), Math.Sign(q) * radius * (1 - Math.Cos(q)));
                bool major = Math.Abs(q) > Math.PI;
                var large = q > 0 ? ArcBranch.CounterclockwiseMajor : ArcBranch.ClockwiseMajor;
                var small = q > 0 ? ArcBranch.CounterclockwiseMinor : ArcBranch.ClockwiseMinor;
                var result = Valid(ArcTo(p, 0, radius, null, major ? large : small));
                Check((Math.Abs(result.Segments[0].SweepRadians) > Math.PI) == major, "Snapped across pi.");
                Invalid("BC-004", ArcTo(p, 0, radius, null, major ? small : large));
            }
        });
        static GeometryOutcome Pinned(params CoordinatePin[] pins) => CoordinateSolver.Solve(new(
            [new("s", CoordinateKind.Line, new(30, 0))], Section.Round(2), default, Pins: pins));
        Run("F03 review / split components share the point tolerance", () =>
        {
            Invalid("BC-004", Pinned(new("s", X: 30 + 9e-9), new("s", Y: 9e-9)));
            Invalid("BC-004", Pinned(new("s", Y: 9e-9), new("s", X: 30 + 9e-9)));
            Valid(Pinned(new("s", X: 30 + 4e-9), new("s", Y: 4e-9), new("s", HeadingRadians: 0)));
            Valid(Pinned(new("s", X: 0, AtStart: true), new("s", X: 30)));
        });
        Run("F03 review / duplicate physical pin component is not two optional limits", () =>
        {
            Invalid("BC-004", Pinned(new("s", X: 30 + 9e-9), new("s", X: 30 - 9e-9)));
            Invalid("BC-004", Pinned(new("s", HeadingRadians: 0), new("s", HeadingRadians: 0)));
        });
        static GeometryOutcome Mirror(Point2 p, Point2 origin, double angle) => CoordinateSolver.Solve(new(
            [new("line", CoordinateKind.Line, p + new Point2(16, 16))], Section.Round(2), p,
            Symmetry: new(origin, angle, false)));
        Run("F03 review / distant axis cannot erase a local offset", () =>
        {
            var origin = new Point2(1e18, 1e18);
            Invalid("BC-013", Mirror(default, origin, Math.PI / 4));
            Invalid("BC-013", Mirror(new(1, 3), origin, Math.PI / 4));
        });
        Run("F03 review / resolved symmetry is invariant to a shift along the axis", () =>
        {
            var p = new Point2(1, 3);
            var s = Valid(Mirror(p, new(1e5, 1e5), Math.PI / 4)).Segments[0];
            Near(3, s.Start.X, "reflected X", 1e-8);
            Near(1, s.Start.Y, "reflected Y", 1e-8);
            var flat = Valid(Mirror(p, new(1e18, 0), 0)).Segments[0];
            Near(1, flat.Start.X, "horizontal shift X", 1e-8);
            Near(-3, flat.Start.Y, "horizontal shift Y", 1e-8);
        });
        Run("F03 review / no axis IDs colliding with generated material IDs", () =>
        {
            foreach (string id in new[] { "left/a", "right/a", "cap/start", "cap/end" })
                Invalid("BC-004", CoordinateSolver.Solve(new([
                    new("a", CoordinateKind.Line, new(10, 0)), new(id, CoordinateKind.Line, new(20, 0))
                ], Section.Round(2), default)));
        });
    }
}
