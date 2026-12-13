using BendCalc.Calculations;

namespace BendCalc.Calculations.UnitTests;

internal static partial class Program
{
    private static readonly SheetGeometry Sheet = new(40, 60, 2, 2, Rad(90), FlangeReference.OutsideVirtualApex);

    private static SheetBendInput Bend(SheetGeometry geometry, double? k = .4, double? ba = null, double? bd = null) =>
        new(geometry, Context, new SheetRule(Demo, Context, geometry.ThicknessMm, geometry.InsideRadiusMm,
            geometry.TurnRad, k, ba, bd));

    private static void SheetTests()
    {
        Case("09-02 ADR-0001 G0 outside 40/60 mm, 90°/K=.4", () =>
        {
            var result = SheetBend.Calculate(Bend(Sheet));
            var flat = Good(result, CalculationStatus.Profiled);
            Near(4, flat.SetbackMm);
            Near(36, flat.StraightAMm);
            Near(56, flat.StraightBMm);
            Near(4.39822971502571, flat.BendAllowanceMm);
            Near(3.60177028497429, flat.BendDeductionMm);
            Near(96.3982297150257, flat.FlatLengthMm);
            Require(flat.Rule.Profile == Demo, "lost input provenance or promoted demonstration");
            Require(result.Method.Formula.Contains("BA") && result.Method.Applicability.Length > 0, "missing method details");
        });

        Case("09-02 alternatives K, BA and BD agree, no double inclusion", () =>
        {
            var byK = SheetBend.Calculate(Bend(Sheet));
            var byBa = SheetBend.Calculate(Bend(Sheet, null, 4.39822971502571));
            var byBd = SheetBend.Calculate(Bend(Sheet, null, null, 3.60177028497429));
            foreach (var result in new[] { byK, byBa, byBd })
                Near(96.3982297150257, Good(result, CalculationStatus.Profiled).FlatLengthMm);
            Require(new[] { byK.Method.Id, byBa.Method.Id, byBd.Method.Id }.Distinct().Count() == 3, "method identity lost");
            Bad(SheetBend.Calculate(Bend(Sheet, .4, 4.398229715)), "BC-012");
            Bad(SheetBend.Calculate(Bend(Sheet, null, 4.398229715, 3.601770285)), "BC-012");
            Bad(SheetBend.Calculate(Bend(Sheet, null)), "BC-001");
        });

        Case("09-03 signed turning angle, zero-length end and independent flange checks", () =>
        {
            foreach (var sign in new[] { -1, +1 })
            {
                var g = Sheet with { TurnRad = sign * Rad(60) };
                Near(98.31335098983347, Good(SheetBend.Calculate(Bend(g)), CalculationStatus.Profiled).FlatLengthMm);
            }
            var end = Sheet with { OutsideAMm = 4 };
            Near(0, Good(SheetBend.Calculate(Bend(end)), CalculationStatus.Profiled).StraightAMm);
            Bad(SheetBend.Calculate(Bend(Sheet with { TurnRad = Rad(170) })), "BC-005", "OutsideAMm");
            Bad(SheetBend.Calculate(Bend(Sheet with { OutsideBMm = 3.99999 })), "BC-005", "OutsideBMm");
            Bad(SheetBend.Calculate(Bend(Sheet with { Reference = FlangeReference.Unspecified })), "BC-004");
        });

        Case("ST-08 exact right-angle setback; reject even one representable step below", () =>
        {
            var exact = Sheet with { OutsideAMm = 4, OutsideBMm = 4 };
            var flat = Good(SheetBend.Calculate(Bend(exact)), CalculationStatus.Profiled);
            Near(4, flat.SetbackMm, 0);
            Near(0, flat.StraightAMm, 0);
            Near(0, flat.StraightBMm, 0);
            Bad(SheetBend.Calculate(Bend(exact with { OutsideBMm = double.BitDecrement(4) })), "BC-005");
            Bad(SheetBend.Calibrate(new(Sheet, 92, true)), "BC-012");
        });

        Case("13-04 G0 inverse K for measured 96 mm and analytic sensitivity", () =>
        {
            var c = Good(SheetBend.Calibrate(new(Sheet, 96, true, .1)));
            Near(4, c.BendAllowanceMm);
            Near(4, c.BendDeductionMm);
            Near(.273239544735163, c.EffectiveK);
            Near(.318309886183791, c.KSensitivityPerMm);
            Near(.0318309886183791, c.KUncertainty!.Value);
            Near(96, Good(SheetBend.Calculate(Bend(Sheet, c.EffectiveK)), CalculationStatus.Profiled).FlatLengthMm);
        });

        Case("09-03/13-04 G6 an inexact radius sum cannot prove zero flange residual", () =>
        {
            var g = Sheet with { InsideRadiusMm = Math.BitIncrement(2), OutsideAMm = 4 };
            Bad(SheetBend.Calculate(Bend(g)), "BC-013");
            Bad(SheetBend.Calibrate(new(g, 60, true)), "BC-013");
        });

        Case("09-03/13-04 G6 near-pi subtraction cannot establish BA or effective K", () =>
        {
            var angle = Math.BitDecrement(Math.BitDecrement(Math.PI));
            var g = Sheet with { TurnRad = angle, OutsideAMm = 7915751864380916d, OutsideBMm = 7915751864380936d };
            Bad(SheetBend.Calculate(Bend(g, null, null, 15831503728761742d)), "BC-013");
            Bad(SheetBend.Calibrate(new(g, 110, true)), "BC-013");
        });

        Case("13-04 ADR-0001 G2 independent 72° sample", () =>
        {
            var geometry = new SheetGeometry(58, 84, 1.8, 2.7, Rad(72), FlangeReference.OutsideVirtualApex);
            var c = Good(SheetBend.Calibrate(new(geometry, 139.6, true)));
            Near(3.269441376024, c.SetbackMm);
            Near(2.4, c.BendDeductionMm);
            Near(4.138882752048, c.BendAllowanceMm);
            Near(.329787913517, c.EffectiveK);
            Require(c.KUncertainty is null, "unspecified uncertainty treated as zero");
            var flat = Good(SheetBend.Calculate(Bend(geometry, c.EffectiveK)), CalculationStatus.Profiled);
            Near(54.730558623976, flat.StraightAMm);
            Near(80.730558623976, flat.StraightBMm);
            Near(139.6, flat.FlatLengthMm);
        });

        Case("13-04 exact 90° forward endpoint K=1 is recovered without clipping", () =>
        {
            var length = Good(SheetBend.Calculate(Bend(Sheet, 1)), CalculationStatus.Profiled).FlatLengthMm;
            Near(98.283185307179593, length, 0);
            Near(1, Good(SheetBend.Calibrate(new(Sheet, length, true))).EffectiveK, 0);
        });

        Case("13-04 exact 60° forward endpoint K=0 is recovered without clipping", () =>
        {
            var g = Sheet with { TurnRad = Rad(60) };
            var length = Good(SheetBend.Calculate(Bend(g, 0)), CalculationStatus.Profiled).FlatLengthMm;
            Near(97.475592948876184, length, 1e-12);
            Near(0, Good(SheetBend.Calibrate(new(g, length, true))).EffectiveK, 0);
        });

        Case("13-04 exact endpoints and adjacent outside lengths are distinct", () =>
        {
            foreach (var degrees in new[] { 60, -60, 90, -90, 120 })
            {
                var g = Sheet with { TurnRad = Rad(degrees) };
                var low = Good(SheetBend.Calculate(Bend(g, 0)), CalculationStatus.Profiled).FlatLengthMm;
                var high = Good(SheetBend.Calculate(Bend(g, 1)), CalculationStatus.Profiled).FlatLengthMm;
                var before = Bad(SheetBend.Calibrate(new(g, double.BitDecrement(low), true)), "BC-012", "EffectiveK");
                var after = Bad(SheetBend.Calibrate(new(g, double.BitIncrement(high), true)), "BC-012", "EffectiveK");
                Require(before.ObservedValue < 0 && after.ObservedValue > 1, "raw outlier was lost or clipped");
                Near(0, Good(SheetBend.Calibrate(new(g, low, true))).EffectiveK, 0);
                Near(1, Good(SheetBend.Calibrate(new(g, high, true))).EffectiveK, 0);
                Require(Good(SheetBend.Calibrate(new(g, double.BitIncrement(low), true))).EffectiveK > 0,
                    "nearby interior length was clipped to K=0");
                Require(Good(SheetBend.Calibrate(new(g, double.BitDecrement(high), true))).EffectiveK < 1,
                    "nearby interior length was clipped to K=1");
            }
        });

        foreach (var (length, allowance) in new[] { (2e16, 8d), (19999999999999996d, 4d) })
        {
            Case($"13-04 G6 rounded endpoint with BA={allowance} mm cannot force a contradictory K", () =>
            {
                // One representable length step is 4 mm, larger than the whole K span π mm.
                // From the input dimensions, BD=2e16−L, BA=8−BD and observed K=BA/π−1.
                foreach (var sign in new[] { -1, 1 })
                {
                    var g = Sheet with { OutsideAMm = 1e16, OutsideBMm = 1e16, TurnRad = sign * Math.PI / 2 };
                    var error = Bad(SheetBend.Calibrate(new(g, length, true)), "BC-013", "EffectiveK");
                    Near(allowance / Math.PI - 1, error.ObservedValue!.Value, 1e-15);
                    Require(error.Unit == "1", "raw dimensionless observation was not retained");
                }
            });
        }

        Case("13-04 G6 tiny turn at ordinary flange lengths loses the rounded endpoint", () =>
        {
            foreach (var sign in new[] { -1, 1 })
            {
                var g = Sheet with { OutsideAMm = 1000, OutsideBMm = 1000, TurnRad = sign * 1e-12 };
                var error = Bad(SheetBend.Calibrate(new(g, 1999.999999999998, true)), "BC-013", "EffectiveK");
                Near(-.023181539494544268, error.ObservedValue!.Value, 1e-15);
            }
        });

        Case("13-04 G6 scaled endpoint match is decided in K, not by the length magnitude", () =>
        {
            var scale = Math.ScaleB(1, 48);
            foreach (var degrees in new[] { 60, -60, 90, -90 })
            foreach (var k in new[] { 0d, 1d })
            {
                var g = new SheetGeometry(40 * scale, 60 * scale, 2 * scale, 2 * scale, Rad(degrees),
                    FlangeReference.OutsideVirtualApex);
                var length = Good(SheetBend.Calculate(Bend(g, k)), CalculationStatus.Profiled).FlatLengthMm;
                Near(k, Good(SheetBend.Calibrate(new(g, length, true))).EffectiveK, 0);
            }
        });

        Case("13-05 a one-ulp outlier is rejected even when inverse arithmetic rounds K to a bound", () =>
        {
            var a = Sheet with { OutsideAMm = 4.1, OutsideBMm = 4.1 };
            var b = a with { OutsideBMm = 4.2 };
            var low = Good(SheetBend.Calculate(Bend(a, 0)), CalculationStatus.Profiled).FlatLengthMm;
            var high = Good(SheetBend.Calculate(Bend(b, 1)), CalculationStatus.Profiled).FlatLengthMm;
            var before = Bad(SheetBend.Calibrate(new(a, double.BitDecrement(low), true)), "BC-012", "EffectiveK");
            var after = Bad(SheetBend.Calibrate(new(b, double.BitIncrement(high), true)), "BC-012", "EffectiveK");
            Near(0, before.ObservedValue!.Value, 0);
            Near(1, after.ObservedValue!.Value, 0);
        });

        Case("NF-05 indistinguishable forward limits make inverse calibration unresolvable", () =>
        {
            var g = Sheet with { TurnRad = 4e-15 };
            foreach (var k in new[] { 0d, .4, 1d })
                Near(100, Good(SheetBend.Calculate(Bend(g, k)), CalculationStatus.Profiled).FlatLengthMm, 0);
            Bad(SheetBend.Calibrate(new(g, 100, true)), "BC-013", "EffectiveK");
        });

        Case("13-05 inverse outliers are observations only, never clamped or applicable", () =>
        {
            var high = Bad(SheetBend.Calibrate(new(Sheet, 99, true)), "BC-012", "EffectiveK");
            var low = Bad(SheetBend.Calibrate(new(Sheet, 94, true)), "BC-012", "EffectiveK");
            Near(1.228169203286535, high.ObservedValue!.Value);
            Near(-.3633802276324186, low.ObservedValue!.Value);
            Require(high.Unit == "1" && low.Unit == "1", "K must be dimensionless");
            Bad(SheetBend.Calculate(Bend(Sheet, high.ObservedValue)), "BC-012");
            Bad(SheetBend.Calculate(Bend(Sheet, low.ObservedValue)), "BC-012");
        });

        Case("13-04 calibration rejects unknown allowances, invalid measurements and unsupported reference", () =>
        {
            Bad(SheetBend.Calibrate(new(Sheet, 96, false)), "BC-012");
            Bad(SheetBend.Calibrate(new(Sheet, 0, true)), "BC-002");
            Bad(SheetBend.Calibrate(new(Sheet, 90, true)), "BC-012");
            Bad(SheetBend.Calibrate(new(Sheet, 96, true, -.1)), "BC-002");
            Bad(SheetBend.Calibrate(new(Sheet with { Reference = FlangeReference.InsideVirtualApex }, 96, true)), "BC-004");
            Bad(SheetBend.Calibrate(new(Sheet with { TurnRad = Rad(170) }, 96, true)), "BC-005");
        });

        Case("ST-08 one-degree inverse measurement exposes high sensitivity", () =>
        {
            var c = Good(SheetBend.Calibrate(new(Sheet with { TurnRad = Rad(1) }, 99.97905427672977, true, .1)));
            Near(.4, c.EffectiveK, 1e-9);
            Near(2.864788975654116, c.KUncertainty!.Value);
        });

        Case("09-02 domains: K endpoints, zero BA, invalid deduction and radii", () =>
        {
            foreach (var k in new[] { 0d, 1d })
                Good(SheetBend.Calculate(Bend(Sheet, k)), CalculationStatus.Profiled);
            Good(SheetBend.Calculate(Bend(Sheet with { InsideRadiusMm = 0 })), CalculationStatus.Profiled);
            Bad(SheetBend.Calculate(Bend(Sheet with { InsideRadiusMm = 0 }, 0)), "BC-012");
            Bad(SheetBend.Calculate(Bend(Sheet, null, 0)), "BC-012");
            Bad(SheetBend.Calculate(Bend(Sheet, null, null, 8)), "BC-012");
            Bad(SheetBend.Calculate(Bend(Sheet with { InsideRadiusMm = -.1 })), "BC-003");
            Bad(SheetBend.Calculate(Bend(Sheet with { OutsideAMm = 0 })), "BC-002");
            Bad(SheetBend.Calculate(Bend(Sheet with { ThicknessMm = 0 })), "BC-002");
            foreach (var rad in new[] { 0, -Math.PI, Math.PI, Rad(181) })
                Bad(SheetBend.Calculate(Bend(Sheet with { TurnRad = rad })), "BC-003");
        });

        Case("13-02 source, version, conditions and dimensions must match exactly", () =>
        {
            var x = Bend(Sheet);
            Bad(SheetBend.Calculate(x with { Rule = x.Rule with { Profile = Demo with { Source = "" } } }), "BC-012");
            Bad(SheetBend.Calculate(x with { Rule = x.Rule with { Profile = Demo with { Version = " " } } }), "BC-012");
            Bad(SheetBend.Calculate(x with { Conditions = Context with { Machine = "Станок 2" } }), "BC-012");
            Bad(SheetBend.Calculate(x with { Rule = x.Rule with { ThicknessMm = 1.99 } }), "BC-012");
            Bad(SheetBend.Calculate(x with { Rule = x.Rule with { InsideRadiusMm = 1.9 } }), "BC-012");
            Bad(SheetBend.Calculate(x with { Rule = x.Rule with { TurnRad = -Rad(90) } }), "BC-012");
        });

        Case("NF-05 sheet rejects non-finite, overflow and loss of scale", () =>
        {
            foreach (var v in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            {
                Bad(SheetBend.Calculate(Bend(Sheet with { OutsideBMm = v })), "BC-002");
                Bad(SheetBend.Calculate(Bend(Sheet with { ThicknessMm = v })), "BC-002");
                Bad(SheetBend.Calculate(Bend(Sheet with { InsideRadiusMm = v })), "BC-003");
                Bad(SheetBend.Calculate(Bend(Sheet with { TurnRad = v })), "BC-003");
                Bad(SheetBend.Calculate(Bend(Sheet, v)), "BC-012");
                Bad(SheetBend.Calculate(Bend(Sheet, null, v)), "BC-012");
                Bad(SheetBend.Calculate(Bend(Sheet, null, null, v)), "BC-012");
                Bad(SheetBend.Calibrate(new(Sheet, v, true)), "BC-002");
                Bad(SheetBend.Calibrate(new(Sheet, 96, true, v)), "BC-002");
            }
            Bad(SheetBend.Calculate(Bend(Sheet with { OutsideAMm = double.MaxValue, OutsideBMm = double.MaxValue })), "BC-013");
            Bad(SheetBend.Calculate(Bend(Sheet with { TurnRad = double.Epsilon })), "BC-013");
            Bad(SheetBend.Calibrate(new(Sheet with { TurnRad = double.Epsilon }, 100, true)), "BC-013");
        });

        Case("ST-03 absence of requests produces diagnostics, not exceptions", () =>
        {
            Bad(SheetBend.Calculate(null), "BC-001");
            Bad(SheetBend.Calibrate(null), "BC-001");
            Bad(RoundTube.Estimate(null), "BC-001");
            Bad(RoundTube.MeasureOvality(null), "BC-001");
            Bad(Springback.Evaluate(null), "BC-001");
        });

        Case("NF-04 proportional scaling preserves K and does not round intermediate lengths", () =>
        {
            foreach (var factor in new[] { .001, .125, 17.3689, 1e6 })
            {
                var g = new SheetGeometry(40 * factor, 60 * factor, 2 * factor, 2 * factor, -Rad(90),
                    FlangeReference.OutsideVirtualApex);
                var flat = Good(SheetBend.Calculate(Bend(g)), CalculationStatus.Profiled);
                Near(96.3982297150257, flat.FlatLengthMm / factor);
                Near(.4, Good(SheetBend.Calibrate(new(g, flat.FlatLengthMm, true))).EffectiveK);
            }
        });
    }
}
