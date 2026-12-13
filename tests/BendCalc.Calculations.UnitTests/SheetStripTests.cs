using System.Collections.Immutable;
using BendCalc.Calculations;

namespace BendCalc.Calculations.UnitTests;

internal static partial class Program
{
    private const FlangeReference OuterProjection = FlangeReference.OutsideVirtualApex;
    private const FlangeReference Tangent = FlangeReference.Tangencies;

    private static readonly DensityRecord StripDensity = new(
        "M", "Демонстрационная полоса", "S", 7800, "TEST_STRATEGY F-09", "1", "", MaterialDataKind.Demonstration);

    private static SheetFold Fold(string id, double degrees = 90, double ri = 2, double k = .4) =>
        new(id, ri, Rad(degrees), new(Demo, Context, 2, ri, Rad(degrees), KFactor: k));

    private static SheetStripInput Strip(double[] lengths, SheetFold[] folds, FlangeReference basis = Tangent) =>
        new(2, Context, [.. lengths.Select((x, i) => new SheetLeg($"S{i}", x, basis))], [.. folds]);

    private static SheetBendTable Table(SheetTableQuantity quantity, params SheetTablePoint[] points) =>
        new(Demo, Context, 2, 2, AngleConvention.TurnRadians, quantity, [.. points]);

    private static SheetFold Tabulated(SheetBendTable table, double degrees = 90) =>
        new("F", 2, Rad(degrees), Table: new(Demo.Id, Demo.Version, table));

    private static SheetStripResult Flat(SheetStripInput input) => Good(SheetStrip.Calculate(input), CalculationStatus.Profiled);

    private static void SheetStripTests()
    {
        // Independent controls from TEST_STRATEGY F-09 and TECHNOLOGY.md, not calls to SheetBend.
        var angle = Strip([40, 60], [Fold("F")], OuterProjection);
        var many = Strip([40, 60, 50],
            [Fold("A"), new("B", 2, -Math.PI / 2, new(Demo, Context, 2, 2, -Math.PI / 2, BendAllowanceMm: 5))],
            OuterProjection);
        var cShape = Strip([10, 20, 50, 20, 10], [Fold("A"), Fold("B"), Fold("C"), Fold("D")]);
        var omega = Strip([10, 20, 60, 20, 10], [Fold("A"), Fold("B", -90), Fold("C", -90), Fold("D")]);
        var exact = Table(SheetTableQuantity.BendAllowance, new SheetTablePoint(Math.PI / 2, 4.3982297150257105));

        Case("09-01 angle: independent flat and real section, not neutral radius", () =>
        {
            var output = SheetStrip.Calculate(angle);
            var r = Good(output, CalculationStatus.Profiled);
            Require(output.Method.Version.Length > 0 && output.Method.Formula.Contains("BA") &&
                output.Method.Source.Contains("https://"), "method identity / source lost");
            Near(96.39822971502571, r.FlatLengthMm);
            Near(36, r.Legs[0].StraightMm);
            Near(56, r.Legs[1].StraightMm);
            var z = r.Zones.Single();
            Near(36, z.StartMm);
            Near(38.19911485751286, z.CenterMm);
            Near(40.39822971502571, z.EndMm);
            Near(4.3982297150257105, z.BendAllowanceMm);
            Near(3.60177028497429, z.BendDeductionMm);
            Near(3, r.Formed.Segments[1].Radius!.Value);
            Near(2, r.Formed.LeftBoundary[1].Radius!.Value);
            Near(4, r.Formed.RightBoundary[1].Radius!.Value);
            Near(92 + 1.5 * Math.PI, r.Formed.Length);
            Require(r.Formed.Segments[1].Id == z.Id && z.Rule.Profile == Demo, "zone provenance");
            Require(r.WidthMm is null && r.MassKg is null && r.AreaMm2 is null, "unknown width inferred");
        });

        Case("09-01 channel and Z sign change mirrors only the second fold", () =>
        {
            foreach (int sign in new[] { 1, -1 })
            {
                var x = Strip([30, 50, 30], [Fold("A"), Fold("B", 90 * sign, 4, .5)]);
                var r = Flat(x);
                Near(122.25221134900019, r.FlatLengthMm);
                Near(30, r.Zones[0].StartMm);
                Near(30 + 1.4 * Math.PI, r.Zones[0].EndMm);
                Near(80 + 1.4 * Math.PI, r.Zones[1].StartMm);
                Near(80 + 3.9 * Math.PI, r.Zones[1].EndMm);
                Near(33 - 35 * sign, r.Formed.Segments[^1].End.X);
                Near(58, r.Formed.Segments[^1].End.Y);
                var changed = Flat(x with { Folds = [x.Folds[0], Fold("B", 90 * sign, 4, .6)] });
                Near(.1 * Math.PI, changed.FlatLengthMm - r.FlatLengthMm);
                Require(r.Zones[0] == changed.Zones[0], "unrelated bend changed");
                Require(r.Formed.Segments.SequenceEqual(changed.Formed.Segments), "K changed physical geometry");
            }
        });

        Case("09-01 C and omega, four independently identified bends", () =>
        {
            var c = Flat(cShape);
            var o = Flat(omega);
            Near(110 + 5.6 * Math.PI, c.FlatLengthMm);
            Near(120 + 5.6 * Math.PI, o.FlatLengthMm);
            Near(-30, c.Formed.Segments[^1].End.X);
            Near(92, o.Formed.Segments[^1].End.X);
            foreach (var r in new[] { c, o })
            {
                Near(0, r.Formed.Segments[^1].End.Y);
                Require(r.Zones.Select(z => z.Id).SequenceEqual(["A", "B", "C", "D"]), "bend identities");
                Require(r.Legs.Length == 5 && r.Formed.Segments.Count == 9, "topology");
                for (var i = 0; i < 4; i++)
                {
                    var z = r.Zones[i];
                    Require(z.StartMm == r.Legs[i].EndMm && z.EndMm == r.Legs[i + 1].StartMm &&
                        z.StartMm < z.CenterMm && z.CenterMm < z.EndMm, "unowned or reversed interval");
                }
            }
        });

        Case("09-02 direct K, BA, BD and each table quantity give the same development", () =>
        {
            var k = Fold("F");
            var ba = k with { Rule = k.Rule! with { KFactor = null, BendAllowanceMm = 4.3982297150257105 } };
            var bd = k with { Rule = k.Rule! with { KFactor = null, BendDeductionMm = 3.60177028497429 } };
            var tableK = Table(SheetTableQuantity.KFactor, new SheetTablePoint(Math.PI / 2, .4));
            var tableBd = Table(SheetTableQuantity.BendDeduction, new SheetTablePoint(Math.PI / 2, 3.60177028497429));
            foreach (var f in new[] { k, ba, bd, Tabulated(tableK), Tabulated(exact), Tabulated(tableBd) })
            {
                var r = Flat(angle with { Folds = [f] });
                Near(96.39822971502571, r.FlatLengthMm);
                var z = r.Zones.Single();
                if (f.Table is null)
                    Require(z.Rule == f.Rule && z.Evidence is null, "direct rule was replaced");
                else
                {
                    var e = z.Evidence!;
                    Require(!e.IsInterpolated && e.Lower == e.Upper && e.Profile == f.Table.Profile &&
                        e.Method.Version.Length > 0 && e.Method.Source.Contains("https://"), "measured evidence lost");
                }
                Require(z.Method == (z.Rule.KFactor.HasValue ? CalculationMethods.SheetK :
                    z.Rule.BendAllowanceMm.HasValue ? CalculationMethods.SheetBA : CalculationMethods.SheetBD),
                    "wrong method recorded");
            }
        });

        Case("09-02 explicit interpolation uses nearest signed nodes and preserves original data", () =>
        {
            foreach (var sign in new[] { -1, 1 })
            {
                var t = Table(SheetTableQuantity.BendAllowance,
                    new(Rad(120 * sign), 11), new(Rad(30 * sign), 1), new(Rad(90 * sign), 5), new(Rad(60 * sign), 3))
                    with { Interpolation = InterpolationRule.PiecewiseLinear };
                var x = angle with { Folds = [Tabulated(t, sign * 75)] };
                var r = Flat(x);
                Near(104 - 8 * Math.Tan(5 * Math.PI / 24), r.FlatLengthMm);
                var z = r.Zones[0];
                Near(4, z.BendAllowanceMm);
                Require(z.Rule.KFactor is null && z.Rule.BendDeductionMm is null && z.Rule.Profile == Demo,
                    "tabulated BA reinterpreted or promoted");
                Require(z.Evidence is { IsInterpolated: true } e && e.Profile == t &&
                    e.Lower.TurnRad < z.TurnRad && e.Upper.TurnRad > z.TurnRad &&
                    e.Lower.Value + e.Upper.Value == 8 && e.Profile.Points[0].Value == 11, "wrong bracket");
            }
        });

        Case("09-02 interpolation applies to the named quantity, not inferred K or BA", () =>
        {
            var t = Table(SheetTableQuantity.BendDeduction, new(Rad(60), 2), new(Rad(120), 6))
                with { Interpolation = InterpolationRule.PiecewiseLinear };
            var r = Flat(angle with { Folds = [Tabulated(t)] });
            Near(96, r.FlatLengthMm);
            Near(4, r.Zones[0].BendDeductionMm);
            Require(r.Zones[0].Rule.KFactor is null && r.Zones[0].Rule.BendAllowanceMm is null, "inferred K / BA");
            var constant = t with { Quantity = SheetTableQuantity.KFactor, Points = [new(Rad(60), .4), new(Rad(120), .4)] };
            Near(96.39822971502571, Flat(angle with { Folds = [Tabulated(constant)] }).FlatLengthMm);
        });

        Case("09-02 no silent interpolation, extrapolation or mirror reuse", () =>
        {
            var t = Table(SheetTableQuantity.KFactor, new(Rad(60), .3), new(Rad(120), .5));
            Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(t)] }), "BC-012");
            var allow = t with { Interpolation = InterpolationRule.PiecewiseLinear };
            foreach (var q in new[] { -Rad(90), Math.BitDecrement(Rad(60)), Math.BitIncrement(Rad(120)) })
                Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(allow) with { TurnRad = q }] }), "BC-012");
            var edge = Flat(angle with { Folds = [Tabulated(allow, 60)] }).Zones[0].Evidence!;
            Require(!edge.IsInterpolated && edge.Value == .3, "measured endpoint replaced");
        });

        Case("09-02 all rows checked, including duplicate, off-direction and invalid unused rows", () =>
        {
            var p = exact.Points[0];
            foreach (var t in new[]
            {
                exact with { Points = [] }, exact with { Points = [p, p] },
                exact with { Points = [p, new(Rad(90), 5)] }, exact with { Points = [p, new(-Rad(30), 2)] },
                exact with { Points = [p, new(Rad(30), double.NaN)] }, exact with { Points = [p, new(Rad(30), 0)] },
                exact with { Quantity = SheetTableQuantity.KFactor, Points = [new(Rad(90), .4), new(Rad(60), 1.01)] },
                exact with { Quantity = SheetTableQuantity.BendDeduction, Points = [new(Rad(90), 3), new(Rad(60), 6)] },
                exact with { Interpolation = (InterpolationRule)99 }, exact with { Quantity = SheetTableQuantity.Unspecified }
            })
                Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(t)] }), "BC-012");
            Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(exact with { Points = [p, new(Math.PI, 4)] })] }), "BC-003");
        });

        Case("09-02 reject mismatched table source, version, convention, stock and setup", () =>
        {
            var f = Tabulated(exact);
            foreach (var t in new[]
            {
                exact with { Reference = Demo with { Id = "another" } }, exact with { Reference = Demo with { Version = "2" } },
                exact with { Reference = Demo with { Source = "" } }, exact with { ThicknessMm = Math.BitIncrement(2) },
                exact with { InsideRadiusMm = Math.BitDecrement(2) }, exact with { Conditions = Context with { Material = "other" } },
                exact with { Conditions = Context with { MaterialState = "other" } },
                exact with { Conditions = Context with { Section = "other" } }, exact with { Conditions = Context with { Orientation = "other" } },
                exact with { Conditions = Context with { Machine = "other" } }, exact with { Conditions = Context with { Tool = "other" } },
                exact with { Conditions = Context with { Process = "other" } }
            })
                Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(t)] }), "BC-012");
            Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(exact with { Convention = AngleConvention.IncludedRadians })] }), "BC-004");
            Bad(SheetStrip.Calculate(angle with { Folds = [f with { Table = f.Table! with { Profile = null! } }] }), "BC-001");
        });

        Case("09-02 independent tool setup allowed, stock identity remains fixed", () =>
        {
            var setup = Context with { Tool = "2", Machine = "B" };
            var f = many.Folds[1];
            var other = f with { Conditions = setup, Rule = f.Rule! with { Conditions = setup } };
            Near(143.39822971502571, Flat(many with { Folds = [many.Folds[0], other] }).FlatLengthMm);
            var mismatch = setup with { Material = "different" };
            var invalid = f with { Conditions = mismatch, Rule = f.Rule! with { Conditions = mismatch } };
            Bad(SheetStrip.Calculate(many with { Folds = [many.Folds[0], invalid] }), "BC-012");
            Bad(SheetStrip.Calculate(many with { Folds = [many.Folds[0], f with { Conditions = setup }] }), "BC-012");
        });

        Case("09-02 one version cannot attest conflicting sources or measured slices", () =>
        {
            var table = Table(SheetTableQuantity.KFactor, new(Rad(60), .3), new(Rad(90), .4));
            var first = Tabulated(table) with { Id = "one" };
            var second = Tabulated(table with { Points = [.. table.Points.Reverse()] }) with { Id = "two" };
            var x = Strip([30, 50, 30], [first, second]);
            Near(110 + 2.8 * Math.PI, Flat(x).FlatLengthMm);
            foreach (var other in new[]
            {
                table with { Reference = Demo with { Status = ProfileStatus.EnterpriseApproved } },
                table with { Reference = Demo with { Source = "another source" } },
                table with { Interpolation = InterpolationRule.PiecewiseLinear },
                table with { Points = [new(Rad(60), .31), new(Rad(90), .4)] }
            })
                Bad(SheetStrip.Calculate(x with { Folds = [first, Tabulated(other) with { Id = "two" }] }), "BC-012");
        });

        Case("09-02 a direct rule cannot raise the status of another bend's source", () =>
        {
            var f = many.Folds[1];
            var raised = f with { Rule = f.Rule! with { Profile = Demo with { Status = ProfileStatus.EnterpriseApproved } } };
            Bad(SheetStrip.Calculate(many with { Folds = [many.Folds[0], raised] }), "BC-012");
            var amended = raised with { Rule = raised.Rule! with { Profile = raised.Rule!.Profile with { Version = "2" } } };
            var r = Flat(many with { Folds = [many.Folds[0], amended] });
            Require(r.Zones[0].Rule.Profile == Demo && r.Zones[1].Rule.Profile.Version == "2", "versions not retained");
        });

        Case("09-02 exactly one applicable method per signed fold", () =>
        {
            var f = angle.Folds[0];
            SheetFold[] invalid = [
                f with { Table = Tabulated(exact).Table }, f with { Rule = f.Rule! with { BendAllowanceMm = 5 } },
                f with { Rule = f.Rule! with { TurnRad = -Math.PI / 2 } }, f with { Rule = f.Rule! with { ThicknessMm = 1.99 } },
                f with { Rule = f.Rule! with { Profile = Demo with { Source = "" } } },
                f with { Rule = f.Rule! with { InsideRadiusMm = 3 } }, f with { Rule = f.Rule! with { KFactor = 1.1 } }
            ];
            foreach (var bad in invalid)
                Bad(SheetStrip.Calculate(angle with { Folds = [bad] }), "BC-012");
            Bad(SheetStrip.Calculate(angle with { Folds = [f with { Rule = null }] }), "BC-001");
        });

        Case("09-02 G6 direct and measured rules share one exact signed key", () =>
        {
            var approved = Demo with { Id = "P", Version = "v1", Status = ProfileStatus.EnterpriseApproved };
            var direct = new SheetFold("A", 2, Math.PI / 2, new(approved, Context, 2, 2, Math.PI / 2, .8));
            var t = Table(SheetTableQuantity.KFactor, new SheetTablePoint(Math.PI / 2, .2)) with { Reference = approved };
            var measured = new SheetFold("B", 2, Math.PI / 2, Table: new("P", "v1", t));
            var changed = direct with { Id = "B", Rule = direct.Rule! with { KFactor = .2 } };
            foreach (var other in new[] { measured, changed })
            {
                Bad(SheetStrip.Calculate(Strip([30, 50, 30], [direct, other])), "BC-012");
                Bad(SheetStrip.Calculate(Strip([30, 50, 30], [other, direct])), "BC-012");
            }
            var equal = changed with { Id = "A" };
            Near(110 + 2.4 * Math.PI, Flat(Strip([30, 50, 30], [equal, measured])).FlatLengthMm);
            var distinct = direct with { Rule = direct.Rule! with { Profile = approved with { Version = "v2" } } };
            Near(110 + 3 * Math.PI, Flat(Strip([30, 50, 30], [distinct, measured])).FlatLengthMm);
            var mirrored = direct with { TurnRad = -Math.PI / 2, Rule = direct.Rule! with { TurnRad = -Math.PI / 2 } };
            Near(110 + 3 * Math.PI, Flat(Strip([30, 50, 30], [mirrored, measured])).FlatLengthMm);
        });

        Case("09-02 G6 unused measured nodes and interpolated target also constrain direct rules", () =>
        {
            var first = Fold("A", 90, 2, .8);
            var offNode = Table(SheetTableQuantity.KFactor, new(Rad(60), .3), new(Rad(90), .2));
            var interpolated = Table(SheetTableQuantity.KFactor, new(Rad(60), .3), new(Rad(120), .5))
                with { Interpolation = InterpolationRule.PiecewiseLinear };
            foreach (var other in new[] { Tabulated(offNode, 60), Tabulated(interpolated) })
            {
                Bad(SheetStrip.Calculate(Strip([30, 50, 30], [first, other])), "BC-012");
                Bad(SheetStrip.Calculate(Strip([30, 50, 30], [other, first])), "BC-012");
            }
        });

        Case("09-02 G6 incompatible ordinate interpretations need independent identities", () =>
        {
            var direct = Fold("A");
            var tabulated = Tabulated(Table(SheetTableQuantity.KFactor, new SheetTablePoint(Math.PI / 2, .4))) with { Id = "A" };
            foreach (var first in new[] { direct, tabulated })
                Bad(SheetStrip.Calculate(Strip([30, 50, 30], [first, Tabulated(exact)])), "BC-012");
        });

        Case("09-03 G6 signed near-pi deductions are not resolved bend allowances", () =>
        {
            // 80-digit evaluation of the exact binary inputs gives 10.430501355225568497
            // and 9.99999457764421554 mm, not the binary64 subtraction result of 10 mm.
            foreach (var sign in new[] { 1, -1 })
            foreach (var (angleRad, bd) in new[]
            {
                (Math.BitDecrement(Math.BitDecrement(Math.PI)), 15831503728761742d),
                (Math.PI - 1e-10, 159999790808.32626)
            })
            {
                var q = sign * angleRad;
                var f = new SheetFold("F", 2, q, new(Demo, Context, 2, 2, q, BendDeductionMm: bd));
                Bad(SheetStrip.Calculate(Strip([40, 60], [f])), "BC-013");
                var t = Table(SheetTableQuantity.BendDeduction, new SheetTablePoint(q, bd));
                Bad(SheetStrip.Calculate(Strip([40, 60], [Tabulated(t) with { TurnRad = q }])), "BC-013");
            }
        });

        Case("09-02 G6 cancellation during interpolation of opposite large BD values", () =>
        {
            // Exact rational interpolation on the represented binary64 abscissas gives
            // BD = -0.08374008904588816 mm; the unguarded arithmetic yielded -0.22204460492503131.
            foreach (var sign in new[] { 1, -1 })
            {
                var a = sign * .49;
                var b = sign * (Math.PI - 1e-14);
                var t = Table(SheetTableQuantity.BendDeduction, new(a, -1e15), new(b, 1e15))
                    with { Interpolation = InterpolationRule.PiecewiseLinear };
                var f = Tabulated(t) with { TurnRad = (a + b) / 2 };
                Bad(SheetStrip.Calculate(Strip([40, 60], [f])), "BC-013");
            }
        });

        Case("09-03 G6 near-pi external projection cannot erase a short leg or create false contact", () =>
        {
            foreach (var sign in new[] { 1, -1 })
            {
                var q = sign * Math.BitDecrement(Math.BitDecrement(Math.PI));
                var f = new SheetFold("F", 2, q, new(Demo, Context, 2, 2, q, BendAllowanceMm: 10));
                foreach (var a in new[] { 7915751864380876d, 7915751864380916d })
                {
                    // Actual straight: -0.215250677612784... or 39.784749322387216... mm.
                    var x = new SheetStripInput(2, Context, [new("A", a, OuterProjection, true), new("B", 60, Tangent)], [f]);
                    Bad(SheetStrip.Calculate(x), "BC-013");
                }
            }
        });

        Case("09-03 G6 exact quarter-turn low bits survive radius summation", () =>
        {
            var r = Math.BitIncrement(2);
            foreach (var sign in new[] { 1, -1 })
            {
                var f = Fold("F", sign * 90, r);
                var terminal = new SheetStripInput(2, Context,
                    [new("A", 4, OuterProjection, true), new("B", 60, Tangent)], [f]);
                Bad(SheetStrip.Calculate(terminal), "BC-013");
                var pair = new SheetStripInput(2, Context, [new("A", 40, Tangent), new("B", 8, OuterProjection, true),
                    new("C", 50, Tangent)], [f, Fold("G", -sign * 90, r)]);
                Bad(SheetStrip.Calculate(pair), "BC-013");
            }
        });

        Case("09-03 G6 common length scale preserves ordinary quarter-turn zero contacts", () =>
        {
            foreach (var s in new[] { 1d, 128d, 1e6 })
            {
                var f = new SheetFold("F", 2 * s, Math.PI / 2, new(Demo, Context, 2 * s, 2 * s, Math.PI / 2, .4));
                var x = new SheetStripInput(2 * s, Context,
                    [new("A", 4 * s, OuterProjection, true), new("B", 60 * s, Tangent)], [f]);
                var result = Flat(x);
                Near(0, result.Legs[0].StraightMm, 0);
                Near(60 + 1.4 * Math.PI, result.FlatLengthMm / s);
            }
        });

        Case("09-03 outside projection removes each setback only once; terminal cuts never subtract", () =>
        {
            var r = Flat(many);
            Near(143.39822971502571, r.FlatLengthMm);
            Near(0, r.Legs[0].StartSetbackMm);
            Near(0, r.Legs[^1].EndSetbackMm);
            Near(4, r.Legs[1].StartSetbackMm);
            Near(4, r.Legs[1].EndSetbackMm);
            Require(r.Legs.Select(l => l.StraightMm).SequenceEqual([36, 52, 46]), "outside dimensions double-counted");
            Near(38.19911485751286, r.Zones[0].CenterMm);
            Near(94.89822971502571, r.Zones[1].CenterMm);
            var same = Flat(Strip([36, 52, 46], [.. many.Folds]));
            Require(r.Zones.SequenceEqual(same.Zones) && r.FlatLengthMm == same.FlatLengthMm, "basis inconsistency");
            var mixed = Flat(many with { Legs = [many.Legs[0], new("S1", 52, Tangent), many.Legs[2]] });
            Near(r.FlatLengthMm, mixed.FlatLengthMm);
            Near(0, mixed.Legs[1].StartSetbackMm);
            Near(0, mixed.Legs[1].EndSetbackMm);
        });

        Case("09-03 opposite turns: actual outer apexes project to 60, not their diagonal", () =>
        {
            var r = Flat(many);
            var a = r.Zones[0];
            var b = r.Zones[1];
            Near(36, a.OuterTangentIn.X);
            Near(-1, a.OuterTangentIn.Y);
            Near(40, a.OuterVirtualApex.X);
            Near(-1, a.OuterVirtualApex.Y);
            Near(40, a.OuterTangentOut.X);
            Near(3, a.OuterTangentOut.Y);
            Near(38, b.OuterVirtualApex.X);
            Near(59, b.OuterVirtualApex.Y);
            Near(60, b.OuterVirtualApex.Y - a.OuterVirtualApex.Y);
            Near(-2, b.OuterVirtualApex.X - a.OuterVirtualApex.X);
        });

        Case("09-03 non-right angle and mirrored direction", () =>
        {
            foreach (var sign in new[] { -1, 1 })
            {
                var r = Flat(Strip([40, 60], [Fold("F", 60 * sign)], OuterProjection));
                Near(98.31335098983347, r.FlatLengthMm);
                Near(4 / Math.Sqrt(3), r.Zones[0].SetbackMm);
                Near(40, r.Zones[0].OuterVirtualApex.X);
                Near(-sign, r.Zones[0].OuterVirtualApex.Y);
                Near(sign * 1.5, r.Formed.Segments[1].End.Y);
            }
        });

        Case("09-03 unequal setbacks, no radius borrowed from adjacent fold", () =>
        {
            var x = Strip([34, 60, 36], [Fold("A"), Fold("B", -90, 4, .5)], OuterProjection);
            var r = Flat(x);
            Near(122.25221134900019, r.FlatLengthMm);
            Near(4, r.Legs[1].StartSetbackMm);
            Near(6, r.Legs[1].EndSetbackMm);
            Near(50, r.Legs[1].StraightMm);
            Bad(SheetStrip.Calculate(x with { Legs = [x.Legs[0], new("S1", Math.BitDecrement(10), OuterProjection), x.Legs[2]] }), "BC-005");
        });

        Case("09-03 negative residual blocks despite a positive total; no terminal double-count", () =>
        {
            foreach (var span in new[] { 7.99, Math.BitDecrement(8) })
                Bad(SheetStrip.Calculate(Strip([40, span, 50], [.. many.Folds], OuterProjection)), "BC-005");
            Bad(SheetStrip.Calculate(Strip([40, 60], [Fold("F", 170)], OuterProjection)), "BC-005");
            Bad(SheetStrip.Calculate(Strip([Math.BitDecrement(4), 60], [Fold("F")], OuterProjection)), "BC-005");
            Bad(SheetStrip.Calculate(Strip([40, 1], [Fold("F")], OuterProjection)), "BC-005");
        });

        Case("09-03 rounded sum of two unequal setbacks must not admit an overlap", () =>
        {
            // 4 + nextUp(4) rounds to exactly 8. The unrounded pair still exceeds 8.
            var ri = Math.BitIncrement(Math.BitIncrement(2));
            var x = Strip([40, 8, 50], [Fold("A"), Fold("B", -90, ri)], OuterProjection);
            Bad(SheetStrip.Calculate(x with { Legs = x.Legs.SetItem(1, x.Legs[1] with { AllowZeroStraight = true }) }), "BC-005");
        });

        Case("09-03 independent three-angle fold sequence, reversed order and mirrored directions", () =>
        {
            // A=100, B=130, C=80, D=70; t=2. Outside total 380 less each adjacent pair of
            // projections, plus separately known neutral arcs: 2.8·π/3, 3.6·π/4, 4.5·2π/3.
            var expected = 380 - 2 * (4 / Math.Sqrt(3) + 5 * (Math.Sqrt(2) - 1) + 6 * Math.Sqrt(3))
                + (2.8 / 3 + .9 + 3) * Math.PI;
            foreach (int sign in new[] { 1, -1 })
            {
                var x = Strip([100, 130, 80, 70], [Fold("A", sign * 60), Fold("B", -sign * 45, 3, .3),
                    Fold("C", sign * 120, 4, .25)], OuterProjection);
                var y = Strip([70, 80, 130, 100], [Fold("C", -sign * 120, 4, .25), Fold("B", sign * 45, 3, .3),
                    Fold("A", -sign * 60)], OuterProjection);
                var forward = Flat(x);
                var reversed = Flat(y);
                Near(expected, forward.FlatLengthMm);
                Near(expected, reversed.FlatLengthMm);
                for (var i = 0; i < 3; i++)
                    Near(forward.Zones[i].CenterMm, expected - reversed.Zones[2 - i].CenterMm);
            }
        });

        Case("09-03 explicit zero residual at terminal and between tangent arcs means no fictitious line", () =>
        {
            var terminal = angle with { Legs = [new("cut", 4, OuterProjection, true), angle.Legs[1]] };
            var z = Flat(terminal);
            Near(0, z.Zones[0].StartMm);
            Require(z.Formed.Segments.Count == 2 && z.Formed.Segments[0].IsArc, "artificial cut extension");
            var zero = Strip([40, 8, 50], [.. many.Folds], OuterProjection);
            Bad(SheetStrip.Calculate(zero), "BC-005");
            var middle = Flat(zero with { Legs = [zero.Legs[0], zero.Legs[1] with { AllowZeroStraight = true }, zero.Legs[2]] });
            Near(middle.Zones[0].EndMm, middle.Zones[1].StartMm, 0);
            Require(middle.Formed.Segments.Count == 4, "zero segment emitted");
        });

        Case("09-04 physical centerline collision versus separate material-only collision", () =>
        {
            var cross = cShape with { Legs = cShape.Legs.SetItem(4, new("tail", 45, Tangent)) };
            Bad(SheetStrip.Calculate(cross), "BC-007");
            var overlap = cross with { Legs = cross.Legs.SetItem(3, new("side", 18.5, Tangent)) };
            Bad(SheetStrip.Calculate(overlap), "BC-008");
            var clear = cross with { Legs = cross.Legs.SetItem(3, new("side", 17.5, Tangent)) };
            Near(142.5 + 5.6 * Math.PI, Flat(clear).FlatLengthMm);
        });

        Case("09-05 width doubles area and mass, not flat length, input density retained", () =>
        {
            var a = Flat(angle with { WidthMm = 100, Density = StripDensity });
            var b = Flat(angle with { WidthMm = 200, Density = StripDensity });
            Near(9639.82297150257, a.AreaMm2!.Value);
            Near(.15038123835544011, a.MassKg!.Value);
            Near(a.FlatLengthMm, b.FlatLengthMm, 0);
            Near(2 * a.AreaMm2.Value, b.AreaMm2!.Value);
            Near(2 * a.MassKg.Value, b.MassKg!.Value);
            Require(a.MassDiagnostics.IsEmpty && a.Density == StripDensity, "unexpected mass diagnostics / source");
        });

        Case("09-05 density unavailable or out of scope leaves flat rectangle intact", () =>
        {
            var x = angle with { WidthMm = 100 };
            var missing = Flat(x);
            Require(missing.MassKg is null && missing.MassDiagnostics.Any(d => d.Code == "BC-010"), "missing density");
            foreach (var density in new[] { StripDensity with { Id = "N" }, StripDensity with { State = "B" },
                StripDensity with { Source = "" }, StripDensity with { DensityKgPerM3 = double.NaN } })
            {
                var r = Flat(x with { Density = density });
                Near(96.39822971502571, r.FlatLengthMm);
                Near(9639.82297150257, r.AreaMm2!.Value);
                Require(r.MassKg is null && r.MassDiagnostics.Any(d => d.Severity == DiagnosticSeverity.Error), "bad mass accepted");
            }
        });

        Case("09-05 published density restricted to the documented sheet dimensions", () =>
        {
            var density = DensityCatalog.All.Single(d => d.Id == "aperam.hrap-304");
            var material = Context with { Material = density.Id, MaterialState = density.State };
            var f = Fold("F");
            var x = angle with { WidthMm = 100, Conditions = material, Density = density,
                Folds = [f with { Rule = f.Rule! with { Conditions = material } }] };
            Near(.15230920294974062, Flat(x).MassKg!.Value);
            var wide = Flat(x with { WidthMm = 2001 });
            Require(wide.MassKg is null && wide.MassDiagnostics.Any(d => d.Code == "BC-012"), "published scope bypass");
        });

        Case("09-01 missing and ambiguous chain metadata fails closed", () =>
        {
            Bad(SheetStrip.Calculate(null), "BC-001");
            Bad(SheetStrip.Calculate(angle with { Folds = [] }), "BC-001");
            Bad(SheetStrip.Calculate(angle with { Legs = default }), "BC-001");
            Bad(SheetStrip.Calculate(angle with { Legs = [angle.Legs[0]] }), "BC-004");
            Bad(SheetStrip.Calculate(angle with { Folds = [null!] }), "BC-001");
            Bad(SheetStrip.Calculate(angle with { Legs = [angle.Legs[0], null!] }), "BC-001");
            Bad(SheetStrip.Calculate(angle with { Conditions = null! }), "BC-001");
            Bad(SheetStrip.Calculate(angle with { Folds = [Fold("S0")] }), "BC-004");
            Bad(SheetStrip.Calculate(angle with { Legs = [angle.Legs[0], angle.Legs[0]] }), "BC-004");
            Bad(SheetStrip.Calculate(angle with { Folds = [Fold(" ")] }), "BC-001");
            foreach (var reference in new[] { FlangeReference.InsideVirtualApex, FlangeReference.Unspecified })
                Bad(SheetStrip.Calculate(angle with { Legs = [new("a", 40, reference), angle.Legs[1]] }), "BC-004");
        });

        Case("09-03 invalid radii, turns, widths, thickness and legs", () =>
        {
            foreach (var q in new[] { 0, -Math.PI, Math.PI, Math.Tau, double.NaN, double.PositiveInfinity })
                Bad(SheetStrip.Calculate(angle with { Folds = [angle.Folds[0] with { TurnRad = q }] }), "BC-003");
            foreach (var value in new[] { -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                Bad(SheetStrip.Calculate(angle with { Folds = [angle.Folds[0] with { InsideRadiusMm = value }] }), "BC-003");
                Bad(SheetStrip.Calculate(angle with { Legs = [new("a", value, Tangent), angle.Legs[1]] }), "BC-002");
                Bad(SheetStrip.Calculate(angle with { WidthMm = value }), "BC-002");
                Bad(SheetStrip.Calculate(angle with { ThicknessMm = value }), "BC-002");
            }
            Bad(SheetStrip.Calculate(angle with { WidthMm = 0 }), "BC-002");
            Bad(SheetStrip.Calculate(angle with { ThicknessMm = 0 }), "BC-002");
            Bad(SheetStrip.Calculate(Strip([40, 60], [Fold("F", ri: 0)])), "BC-008");
        });

        Case("09-04 lost zones, unresolvable interpolation and overflow are not usable", () =>
        {
            var f = Fold("F");
            var tiny = f with { Rule = f.Rule! with { KFactor = null, BendAllowanceMm = 1e-16 } };
            Bad(SheetStrip.Calculate(angle with { Folds = [tiny] }), "BC-013");
            Bad(SheetStrip.Calculate(angle with { WidthMm = double.MaxValue }), "BC-013");
            var t = Table(SheetTableQuantity.KFactor, new(Rad(60), .4), new(Rad(120), Math.BitIncrement(.4)))
                with { Interpolation = InterpolationRule.PiecewiseLinear };
            Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(t)] }), "BC-013");
        });

        Case("09-01 complexity bounded before expensive checks", () =>
        {
            var tooMany = SheetStrip.MaximumFolds + 1;
            Bad(SheetStrip.Calculate(Strip(new double[tooMany + 1], new SheetFold[tooMany])), "BC-004");
            var points = new SheetTablePoint[SheetStrip.MaximumTableRows + 1];
            var table = Table(SheetTableQuantity.BendAllowance, points);
            var d = Bad(SheetStrip.Calculate(angle with { Folds = [Tabulated(table)] }), "BC-012");
            Require(d.Parameter.Contains("Table"), "unexpected diagnostic");
        });
    }
}

