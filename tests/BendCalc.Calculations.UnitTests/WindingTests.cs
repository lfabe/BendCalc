using BendCalc.Calculations;

namespace BendCalc.Calculations.UnitTests;

internal static partial class Program
{
    private static void WindingTests()
    {
        var ring = new RingInput(10, 2);
        var arc = new CircularArcInput(10, Math.PI, 2);
        var spiral = new ArchimedeanInput(20, 3 / Math.PI, 4 * Math.PI, 2);
        var helix = new HelixInput(20, 15, 2.5, 6);

        Case("12-01 COIL ring vs two half arcs and a nearly closed arc", () =>
        {
            var circle = Good(WindingCalculation.Calculate(ring));
            var half = Good(WindingCalculation.Calculate(arc));
            var open = Good(WindingCalculation.Calculate(arc with { SweepRad = Rad(359) }));
            Near(62.831853071795865, circle.CurveLengthMm);
            Near(circle.CurveLengthMm, 2 * half.TotalLengthMm);
            Require(circle.IsClosed && circle.Start == circle.End, "ring not closed");
            Require(!half.IsClosed && !open.IsClosed && open.Start != open.End, "automatic closure");
            Near(-10, half.End.X);
            Near(0, half.End.Y);
            Near(62.65732014659643, open.CurveLengthMm);
            Bad(WindingCalculation.Calculate(arc with { SweepRad = Math.Tau }), "BC-003");
            Bad(WindingCalculation.Calculate(arc with { SweepRad = 0 }), "BC-003");
            Bad(WindingCalculation.Calculate(ring with { AxisRadiusMm = 0 }), "BC-003");
        });

        Case("12-01 signed arc sweep and initial azimuth rotate coordinates, not length", () =>
        {
            var quarter = Good(WindingCalculation.Calculate(arc with { SweepRad = -Math.PI / 2, StartAngleRad = Math.PI / 2 }));
            Near(0, quarter.Start.X);
            Near(10, quarter.Start.Y);
            Near(10, quarter.End.X);
            Near(0, quarter.End.Y);
            Near(15.707963267948966, quarter.TotalLengthMm);
            var small = Good(WindingCalculation.Calculate(arc with { SweepRad = 1e-10 }));
            Require(!small.IsClosed && small.End != small.Start, "short arc promoted to closed");
            Near(1e-9, small.CurveLengthMm, 1e-20);
        });

        Case("12-02 COIL Archimedean integral and independently minimized spacing", () =>
        {
            var value = Good(WindingCalculation.Calculate(spiral));
            Require(value.IntegrationPanels > 0 && value.EstimatedErrorMm > 0 &&
                value.EstimatedErrorMm <= spiral.AbsoluteToleranceMm, "uncontrolled quadrature");
            Near(326.949963329309213476, value.CurveLengthMm, value.EstimatedErrorMm);
            Near(32, value.EndRadiusMm);
            Near(20, value.Start.X);
            Near(32, value.End.X);
            Near(0, value.End.Y);
            Near(5.994743826937980, value.MinimumTurnDistanceMm!.Value);
            Near(6.272179293064998, value.ClosestParameterGapRad!.Value);
            Near(3.994743826937980, value.CenterlineMarginMm!.Value);
            Require(!value.IsClosed && value.RiseMm == 0, "spiral misclassified");
        });

        Case("12-02 reversed spiral uses the same inner-end spacing and verified length", () =>
        {
            var reversed = Good(WindingCalculation.Calculate(spiral with { StartRadiusMm = 32, SweepRad = -4 * Math.PI,
                AbsoluteToleranceMm = 1e-9 }));
            Near(20, reversed.EndRadiusMm);
            Near(326.949963329309213476, reversed.TotalLengthMm, reversed.EstimatedErrorMm);
            Near(5.994743826937980, reversed.MinimumTurnDistanceMm!.Value);
            var inward = Good(WindingCalculation.Calculate(spiral with { StartRadiusMm = 32, RadialRateMmPerRad = -3 / Math.PI }));
            Near(20, inward.End.X);
            Near(5.994743826937980, inward.MinimumTurnDistanceMm!.Value);
        });

        Case("12-02 controlled precision rejects exhausted budgets or collapsed radial domain", () =>
        {
            Bad(WindingCalculation.Calculate(spiral with { MaxPanels = 2, AbsoluteToleranceMm = 1e-10 }), "BC-013");
            Bad(WindingCalculation.Calculate(spiral with { AbsoluteToleranceMm = 1e-18 }), "BC-013");
            Bad(WindingCalculation.Calculate(spiral with { AbsoluteToleranceMm = 0 }), "BC-012");
            Bad(WindingCalculation.Calculate(spiral with { RadialRateMmPerRad = 0 }), "BC-012");
            Bad(WindingCalculation.Calculate(spiral with { RadialRateMmPerRad = 1e-30 }), "BC-013");
            Bad(WindingCalculation.Calculate(spiral with { StartRadiusMm = 0 }), "BC-003");
            Bad(WindingCalculation.Calculate(spiral with { SweepRad = -10 * Math.PI }), "BC-003");
        });

        Case("12-03 COIL fractional helix: rise, straight ends and transitions counted exactly once", () =>
        {
            var value = Good(WindingCalculation.Calculate(helix with { Ends = new(3, 5, .25, .75) }));
            Near(161.49384199629221945, value.CurveLengthMm);
            Near(37.5, value.RiseMm);
            Near(8, value.StraightLengthMm);
            Near(1, value.TransitionLengthMm);
            Near(170.49384199629221945, value.TotalLengthMm);
            Near(-10, value.End.X);
            Near(0, value.End.Y);
            Near(37.5, value.End.Z);
            Require(!value.IsClosed && value.Ends == new WindingEnds(3, 5, .25, .75), "end data lost");
            Near(169.49384199629221945, Good(WindingCalculation.Calculate(helix with { Ends = new(3, 5) })).TotalLengthMm);
            Near(-37.5, Good(WindingCalculation.Calculate(helix with { PitchMm = -15 })).RiseMm);
            Bad(WindingCalculation.Calculate(helix with { Ends = new(3, -5) }), "BC-002");
            Bad(WindingCalculation.Calculate(helix with { Ends = new(3, 5, -1) }), "BC-002");
        });

        Case("12-04 COIL pitch equal to wire diameter still overlaps", () =>
        {
            var overlap = Bad(WindingCalculation.Calculate(helix with { PitchMm = 6 }), "BC-008", "MinimumTurnDistanceMm");
            Near(5.972821710605441, overlap.ObservedValue!.Value);
            Require(overlap.Unit == "мм", "missing spacing units");
            var touch = Bad(WindingCalculation.Calculate(helix with { PitchMm = 6.02755284524570 }), "BC-013");
            Near(3, touch.ObservedValue!.Value);
            var clear = Good(WindingCalculation.Calculate(helix with { PitchMm = 6.1 }));
            Near(6.071446015991196, clear.MinimumTurnDistanceMm!.Value);
            Near(.071446015991196, clear.CenterlineMarginMm!.Value);
            Near(6.224483334685124, clear.ClosestParameterGapRad!.Value);
            Near(clear.MinimumTurnDistanceMm.Value, Good(WindingCalculation.Calculate(helix with { PitchMm = -6.1 })).MinimumTurnDistanceMm!.Value);
        });

        Case("12-04 finite support: boundary beats a stationary point beyond the wound section", () =>
        {
            var shortHelix = Good(WindingCalculation.Calculate(helix with { Turns = .9, PitchMm = 6 }));
            Near(8.207106745072255, shortHelix.MinimumTurnDistanceMm!.Value);
            Near(.9 * Math.Tau, shortHelix.ClosestParameterGapRad!.Value);
            var steep = Good(WindingCalculation.Calculate(helix with { PitchMm = 100 }));
            Near(53.85164807134504, steep.MinimumTurnDistanceMm!.Value);
            Near(Math.PI, steep.ClosestParameterGapRad!.Value);
            var quarter = Good(WindingCalculation.Calculate(helix with { Turns = .25, PitchMm = .01 }));
            Require(quarter.MinimumTurnDistanceMm is null && quarter.CenterlineMarginMm is null,
                "adjacent points of one continuous segment compared as neighboring turns");
        });

        Case("12-04 spiral pitch cannot stand in for minimum separation", () =>
        {
            var bad = Bad(WindingCalculation.Calculate(spiral with { RadialRateMmPerRad = 1 / Math.PI }), "BC-008");
            Near(1.999769759486865, bad.ObservedValue!.Value);
            var finite = Good(WindingCalculation.Calculate(spiral with { SweepRad = .9 * Math.Tau }));
            Near(14.93983713817033, finite.MinimumTurnDistanceMm!.Value);
            var steep = Good(WindingCalculation.Calculate(new ArchimedeanInput(2, 4 / Math.PI, 4 * Math.PI, 1)));
            Near(7.666265508628826, steep.MinimumTurnDistanceMm!.Value);
            Near(127.03345961522905, steep.CurveLengthMm, steep.EstimatedErrorMm);
        });

        Case("12-04 local curvature must accommodate the circular section even below half a turn", () =>
        {
            Bad(WindingCalculation.Calculate(ring with { WireDiameterMm = 20 }), "BC-008");
            Bad(WindingCalculation.Calculate(arc with { SweepRad = .1, WireDiameterMm = 21 }), "BC-008");
            Bad(WindingCalculation.Calculate(new ArchimedeanInput(1, 1, .1, 2)), "BC-008");
            Bad(WindingCalculation.Calculate(helix with { Turns = .25, PitchMm = 1, WireDiameterMm = 21 }), "BC-008");
        });

        Case("12 waypoints are reproducible 3D samples, not inputs to length", () =>
        {
            foreach (var input in new WindingInput[] { ring, arc, spiral, helix })
            {
                var a = Good(WindingCalculation.Calculate(input));
                var b = Good(WindingCalculation.Calculate(input));
                Require(a.Start == a.Waypoints[0] && a.End == a.Waypoints[^1] &&
                    a.Waypoints.Length >= 3 && a.Waypoints.SequenceEqual(b.Waypoints), "inconsistent sampled path");
                Require(a.Waypoints.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z)),
                    "invalid waypoint coordinate");
                Near(a.TotalLengthMm, b.TotalLengthMm, 0);
                Require(a.ClearanceScope.Length > 0 && a.EstimatedErrorMm >= 0, "missing qualification");
            }
            var coil = Good(WindingCalculation.Calculate(helix));
            foreach (var pt in coil.Waypoints)
                Near(100, pt.X * pt.X + pt.Y * pt.Y);
        });

        Case("12-03 each whole helix turn ends at exactly the same azimuth", () =>
        {
            foreach (var turns in new[] { 1, 11, 13, 31, 97, 1001 })
            {
                var r = Good(WindingCalculation.Calculate(helix with { Turns = turns, StartAngleRad = .731 }));
                Near(r.Start.X, r.End.X, 0);
                Near(r.Start.Y, r.End.Y, 0);
                Near(15d * turns, r.End.Z, 0);
            }
        });

        Case("12-04 independent quadrature and separation controls across monotonicity regimes", () =>
        {
            // 50-decimal quadrature and derivative roots isolated on a uniform partition
            // of [π,min(3π,span)], independent of the implementation's inflection partition.
            (WindingInput Input, double Length, double Minimum, double Gap)[] cases =
            [
                (new HelixInput(8.4, 11.5, .99, 1), 28.49840637191318331, 10.17951374084243771, Math.PI),
                (new HelixInput(8.4, 12.1, 7, 1), 203.2182448514463282, 10.35193218679488839, Math.PI),
                (new HelixInput(20, 20, 1, 1), 65.93816618951230318, 19.03083114085566062, 5.671070499666979261),
                (new HelixInput(20, 17, .74, 1), 48.1673597783251258, 19.25654444353562297, 4.649557127312893993),
                (new HelixInput(4, 4.5, 1.2, 1), 16.01735575558896121, 4.224574640830033857, 5.500298561422836419),
                (new HelixInput(20, 5, .53, 1), 33.40615587741876556, 20.08681035271000253, 3.330088212805180833),
                (new ArchimedeanInput(3, 4.5, 2 * Math.Tau, .1), 399.2928152886364031, 20.13716694115406957, Math.PI),
                (new ArchimedeanInput(3, 1, Math.Tau, .1), 39.14752411347379082, 6.170197267346543615, 6.055468714812935921),
                (new ArchimedeanInput(3, .2, .7 * Math.Tau, .1), 15.15482247154752104, 5.589714824063451622, 4.398229715025710534),
                (new ArchimedeanInput(22, .07, 10 * Math.Tau, .1), 1520.481608088670833, .4398207887790060923, 6.283122943797819534),
                (new ArchimedeanInput(.55, 1.2, 2.5 * Math.Tau, .1), 158.6267286998969859, 4.869911184307751886, Math.PI),
                (new ArchimedeanInput(1.45, 1, .85 * Math.Tau, .1), 22.75219247207346679, 6.041592653589793238, Math.PI)
            ];
            foreach (var sample in cases)
            {
                var r = Good(WindingCalculation.Calculate(sample.Input));
                Near(sample.Length, r.CurveLengthMm, r.EstimatedErrorMm);
                Near(sample.Minimum, r.MinimumTurnDistanceMm!.Value);
                Near(sample.Gap, r.ClosestParameterGapRad!.Value);
            }
        });

        Case("12-04 signed centerline margin does not depend on drawing resolution", () =>
        {
            var basis = Good(WindingCalculation.Calculate(helix));
            foreach (var scale in new[] { .001, 2, 1e6 })
            {
                var r = Good(WindingCalculation.Calculate(new HelixInput(
                    20 * scale, 15 * scale, 2.5, 6 * scale, StartAngleRad: 2.33)));
                Near(basis.CurveLengthMm, r.CurveLengthMm / scale);
                Near(basis.CenterlineMarginMm!.Value, r.CenterlineMarginMm!.Value / scale);
            }
            Bad(WindingCalculation.Calculate(helix with { PitchMm = 1e-200 }), "BC-013");
        });

        Case("12-04 finite helix: centerline margin is not a disk collision test", () =>
        {
            var shortCoil = Good(WindingCalculation.Calculate(new HelixInput(20, 6, .95, 7)));
            Near(6.502207066909612, shortCoil.MinimumTurnDistanceMm!.Value);
            Near(-.497792933090388, shortCoil.CenterlineMarginMm!.Value);
            Near(8.76258025536728865, shortCoil.CriticalDiskRadiusMm!.Value);
            var longer = Good(WindingCalculation.Calculate(new HelixInput(20, 6, .99, 6)));
            Near(3.13886203195176384, longer.CriticalDiskRadiusMm!.Value);
            Require(longer.CenterlineMarginMm < 0 && longer.ClearanceScope.Contains("не является зазором"),
                "reported a physical gap from two axis points");
        });

        Case("12-04 first endpoint contact: both sides and numerically unresolved equality", () =>
        {
            var boundary = new HelixInput(20, 6, .9906954067997661, 6);
            Bad(WindingCalculation.Calculate(boundary), "BC-013");
            var before = Good(WindingCalculation.Calculate(boundary with { Turns = .9906954067897661 }));
            Near(3.00000000100083, before.CriticalDiskRadiusMm!.Value, 1e-12);
            Bad(WindingCalculation.Calculate(boundary with { Turns = .9906954068097661 }), "BC-008");
        });

        Case("12-04 helix critical radii by independent intersection of symmetric normal planes", () =>
        {
            // 75-decimal geometric control: intersect the planes at ±q, then compute the
            // larger distance from the midpoint on their common line to the two centers.
            (double D, double P, double N, double Expected)[] references =
            [
                (20, 6, .495, 10.091189065278104),
                (20, 6, .66, 10.091189065278104),
                (20, 6, .75, 10.042790720965607),
                (20, 6, .9, 9.597692921983631),
                (20, 6, .990958678225, 2.98641085530272058),
                (20, -6, .991, 2.98641085530272058),
                (20, 6, 1, 2.98641085530272058),
                (20, 6, 2.5, 2.98641085530272058),
                (20, 6.1, 2.5, 3.035723007995598),
                (20, 15, 2.5, 7.293052515610233),
                (20, 65, 1, 20.702050022221927),
                (8.4, 11.5, .99, 4.997602770041617),
                (4, 4.5, 1.2, 2.1122873204150169),
                (20, 28.5, 1, 12.057453285337221),
                (20, 30, .99, 12.2797266319526),
                (20, 1000, 1.2, 2543.0295910584443)
            ];
            foreach (var (d, pitch, n, radius) in references)
            {
                var value = Good(WindingCalculation.Calculate(new HelixInput(d, pitch, n, 1)));
                Require(value.CriticalDiskRadiusMm.HasValue, "missing helix disk threshold");
                Near(radius, value.CriticalDiskRadiusMm!.Value);
                var justBelow = Good(WindingCalculation.Calculate(new HelixInput(d, pitch, n, 2 * radius * (1 - 1e-8))));
                Near(radius, justBelow.CriticalDiskRadiusMm!.Value);
                Bad(WindingCalculation.Calculate(new HelixInput(d, pitch, n, 2 * radius * (1 + 1e-8))), "BC-008");
            }
        });

        Case("12-04 near a full revolution retain the small missing angle and tiny root offset", () =>
        {
            // Inputs are the exact binary64 turn counts, not their rounded decimal labels.
            var near = new HelixInput(2e8, 6, double.BitDecrement(1), 7);
            var end = Good(WindingCalculation.Calculate(near));
            Near(17_864_191.918653664, end.CriticalDiskRadiusMm!.Value, 1e-6);
            Bad(WindingCalculation.Calculate(near with { Turns = 1 }), "BC-008");
            var below = Good(WindingCalculation.Calculate(new HelixInput(2e6, 6, .999999999999, 7)));
            Near(88089.17423489205, below.CriticalDiskRadiusMm!.Value, 1e-7);
            var above = Good(WindingCalculation.Calculate(new HelixInput(2e6, 6, .9999999999991, 5)));
            Near(2.999999999998632, above.CriticalDiskRadiusMm!.Value, 1e-12);
        });

        Case("12-04 normal-disk decisions are scale invariant across a wide exponent range", () =>
        {
            foreach (var scale in new[] { 1e-100, .001, 1d, 1e6, 1e100 })
            {
                var valid = Good(WindingCalculation.Calculate(new HelixInput(20 * scale, -6 * scale, .99, 6 * scale)));
                Near(3.138862031951764, valid.CriticalDiskRadiusMm!.Value / scale);
                Bad(WindingCalculation.Calculate(new HelixInput(20 * scale, -6 * scale, .991, 6 * scale)), "BC-008");
                Bad(WindingCalculation.Calculate(new HelixInput(20 * scale, 6.02755284524570 * scale, 1, 6 * scale)), "BC-013");
            }
        });

        Case("12-04 uncertain bifurcation sign fails closed", () =>
        {
            Bad(WindingCalculation.Calculate(new HelixInput(20, 29.28487645907411, 2, 1)), "BC-013");
        });

        Case("12-04 Archimedean centerline filter is explicitly conservative", () =>
        {
            var notProven = Bad(WindingCalculation.Calculate(spiral with { RadialRateMmPerRad = 1 / Math.PI }), "BC-008");
            Require(notProven.Reason.Contains("не подтверждён") && !notProven.Reason.Contains("перекрывается"),
                "unjustified claim of physical overlap");
            var clear = Good(WindingCalculation.Calculate(spiral));
            Require(clear.CriticalDiskRadiusMm is null && clear.ClearanceScope.Contains("консерватив"),
                "Archimedean spacing described as exact disk geometry");
        });

        Case("12 invalid dimensions, domains, extreme arithmetic and non-finite coordinates", () =>
        {
            Bad(WindingCalculation.Calculate(null), "BC-001");
            foreach (var x in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            {
                Bad(WindingCalculation.Calculate(ring with { WireDiameterMm = x }), "BC-002");
                Bad(WindingCalculation.Calculate(arc with { StartAngleRad = x }), "BC-003");
                Bad(WindingCalculation.Calculate(spiral with { SweepRad = x }), "BC-003");
                Bad(WindingCalculation.Calculate(helix with { PitchMm = x }), "BC-002");
                Bad(WindingCalculation.Calculate(helix with { Ends = new(1, 1, x, 0) }), "BC-002");
            }
            Bad(WindingCalculation.Calculate(helix with { AxisDiameterMm = 0 }), "BC-002");
            Bad(WindingCalculation.Calculate(helix with { Turns = 0 }), "BC-003");
            Bad(WindingCalculation.Calculate(helix with { PitchMm = 0 }), "BC-002");
            Bad(WindingCalculation.Calculate(helix with { Turns = 1e12 }), "BC-012");
            Bad(WindingCalculation.Calculate(helix with { PitchMm = double.MaxValue }), "BC-013");
            Bad(WindingCalculation.Calculate(ring with { AxisRadiusMm = double.MaxValue }), "BC-013");
        });
    }
}
