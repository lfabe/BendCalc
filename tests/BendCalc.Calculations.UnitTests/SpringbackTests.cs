using BendCalc.Calculations;

namespace BendCalc.Calculations.UnitTests;

internal static partial class Program
{
    private static void SpringbackTests()
    {
        var scope = new SpringbackScope(Context, 2, AngleConvention.TurnRadians, SpringbackRadiusBasis.Inside);
        var p35 = new SpringbackPoint(Rad(35), Rad(36));
        var p60 = new SpringbackPoint(Rad(60), Rad(62.2));
        var p90 = new SpringbackPoint(Rad(90), Rad(93.4));
        var profile = new SpringbackProfile(Demo, scope, [p35, p60, p90]);
        var interpolating = profile with { Interpolation = InterpolationRule.PiecewiseLinear };
        var input = new SpringbackInput(Rad(75), scope, Demo.Id, Demo.Version, interpolating);

        Case("13-06/14-06 ADR-0001 G2 explicitly enabled neighboring interpolation", () =>
        {
            var result = Springback.Evaluate(input);
            var a = Good(result, CalculationStatus.Profiled);
            Near(77.8, double.RadiansToDegrees(a.LoadedRad));
            Near(2.8, double.RadiansToDegrees(a.CompensationRad));
            Near(75, double.RadiansToDegrees(a.ReleasedRad));
            Require(a.IsInterpolated && a.Lower == p60 && a.Upper == p90, "incorrect bracketing points");
            Require(a.Profile == Demo, "source status was promoted or dropped");
            Require(result.Method.Source.Contains("bend-tech.com") && result.Method.Formula.Contains("BendCalc"),
                "source for pairs and interpolation policy must be distinct");
        });

        Case("13-06 exact-only default, endpoints included, no extrapolation", () =>
        {
            Bad(Springback.Evaluate(input with { Profile = profile }), "BC-012");
            foreach (var node in new[] { p35, p60, p90 })
            {
                var result = Good(Springback.Evaluate(input with { Profile = profile, TargetReleasedRad = node.ReleasedRad }),
                    CalculationStatus.Profiled);
                Require(!result.IsInterpolated && result.Upper == node && result.Lower == node, "node not preserved");
                Near(node.LoadedRad, result.LoadedRad, 0);
            }
            foreach (var value in new[] { Rad(95), double.BitIncrement(p90.ReleasedRad), double.BitDecrement(p35.ReleasedRad), -Rad(60) })
                Bad(Springback.Evaluate(input with { TargetReleasedRad = value }), "BC-012");
            Bad(Springback.Evaluate(input with { TargetReleasedRad = double.BitIncrement(p60.ReleasedRad), Profile = profile }), "BC-012");
        });

        Case("11-05/14-06 tube-specific measured pair: released 87° requires loaded 90°", () =>
        {
            var tube = new SpringbackScope(new("M", "S", "Труба 38,1 × 1,65 мм", "шов сверху",
                "Трубогиб 1", "Ролик 1", "Гибка на оправке"), 76.2, AngleConvention.TurnRadians,
                SpringbackRadiusBasis.Centerline);
            var tubeProfile = new SpringbackProfile(Demo with { Id = "tube" }, tube, [new(Rad(87), Rad(90))]);
            var request = new SpringbackInput(Rad(87), tube, "tube", Demo.Version, tubeProfile);
            Near(3, double.RadiansToDegrees(Good(Springback.Evaluate(request),
                CalculationStatus.Profiled).CompensationRad));
            Bad(Springback.Evaluate(request with { Profile = profile, ProfileId = Demo.Id }), "BC-012");
        });

        Case("14-06 sign preserved for explicitly measured negative turns", () =>
        {
            var negative = interpolating with { Points = [new(-Rad(60), -Rad(62.2)), new(-Rad(90), -Rad(93.4))] };
            var estimate = Good(Springback.Evaluate(input with { TargetReleasedRad = -Rad(75), Profile = negative }),
                CalculationStatus.Profiled);
            Near(-77.8, double.RadiansToDegrees(estimate.LoadedRad));
            Near(-2.8, double.RadiansToDegrees(estimate.CompensationRad));
        });

        Case("13-02 reject profile ID, revision, conditions, units and radius mismatch", () =>
        {
            Bad(Springback.Evaluate(input with { Profile = null }), "BC-001");
            Bad(Springback.Evaluate(input with { ProfileId = "other" }), "BC-012");
            Bad(Springback.Evaluate(input with { ProfileVersion = "2" }), "BC-012");
            Bad(Springback.Evaluate(input with { Scope = scope with { RadiusMm = 2.1 } }), "BC-012");
            foreach (var c in new[]
            {
                Context with { Material = "X" }, Context with { MaterialState = "X" },
                Context with { Machine = "X" }, Context with { Tool = "X" },
                Context with { Orientation = "X" }, Context with { Process = "X" }, Context with { Section = "X" }
            })
                Bad(Springback.Evaluate(input with { Scope = scope with { Conditions = c } }), "BC-012");
            foreach (var convention in new[] { AngleConvention.Unspecified, AngleConvention.IncludedRadians, AngleConvention.TurnDegrees })
            {
                var other = scope with { Convention = convention };
                Bad(Springback.Evaluate(input with { Scope = other, Profile = interpolating with { Scope = other }}), "BC-004");
            }
            var noMachine = scope with { Conditions = Context with { Machine = " " } };
            Bad(Springback.Evaluate(input with { Scope = noMachine, Profile = interpolating with { Scope = noMachine }}), "BC-012");
        });

        Case("13-02 equal numeric radii cannot cross measurement bases", () =>
        {
            var axial = scope with { RadiusBasis = SpringbackRadiusBasis.Centerline };
            Bad(Springback.Evaluate(input with { Scope = axial }), "BC-012");
            var unknown = scope with { RadiusBasis = SpringbackRadiusBasis.Unspecified };
            Bad(Springback.Evaluate(input with { Scope = unknown, Profile = interpolating with { Scope = unknown }}), "BC-004");
            var invalidAxial = axial with { RadiusMm = 0 };
            Bad(Springback.Evaluate(input with { Scope = invalidAxial, Profile = interpolating with { Scope = invalidAxial }}), "BC-003");
        });

        Case("NF-06 bound untrusted table before copying or sorting", () =>
        {
            var excess = interpolating with { Points = [.. Enumerable.Repeat(p60, 100_001)] };
            Bad(Springback.Evaluate(input with { Profile = excess, TargetReleasedRad = p60.ReleasedRad }), "BC-012");
        });

        Case("13-03 no status elevation; unknown status, source or interpolation invalid", () =>
        {
            foreach (var status in new[] { ProfileStatus.Demonstration, ProfileStatus.User, ProfileStatus.Experimental,
                ProfileStatus.EnterpriseApproved })
            {
                var original = Demo with { Status = status };
                var actual = Good(Springback.Evaluate(input with { Profile = interpolating with { Reference = original }}),
                    CalculationStatus.Profiled);
                Require(actual.Profile == original, "source status changed");
            }
            foreach (var invalid in new[] { Demo with { Source = " " }, Demo with { Version = "" }, Demo with { Author = "" },
                Demo with { Date = default }, Demo with { Id = "" }, Demo with { Status = (ProfileStatus)999 } })
                Bad(Springback.Evaluate(input with { Profile = interpolating with { Reference = invalid }}), "BC-012");
            Bad(Springback.Evaluate(input with { Profile = interpolating with { Interpolation = (InterpolationRule)99 }}), "BC-012");
        });

        Case("13-06 unordered and identical samples are equivalent without mutating the input", () =>
        {
            var shuffled = interpolating with { Points = [p90, p60, p35, p60] };
            var estimate = Good(Springback.Evaluate(input with { Profile = shuffled }), CalculationStatus.Profiled);
            Near(77.8, double.RadiansToDegrees(estimate.LoadedRad));
            Require(shuffled.Points.Length == 4 && shuffled.Points[0] == p90, "changed the measurements");
            var one = profile with { Points = [p35] };
            Good(Springback.Evaluate(input with { Profile = one, TargetReleasedRad = p35.ReleasedRad }), CalculationStatus.Profiled);
            Bad(Springback.Evaluate(input with { Profile = one }), "BC-012");
        });

        Case("13-06 reject ambiguous, flat or non-monotone table even at a good node", () =>
        {
            foreach (var invalid in new[]
            {
                interpolating with { Points = [p35, p60, p90, new(p60.ReleasedRad, Rad(64))] },
                interpolating with { Points = [p35, p60, new(Rad(90), Rad(62.2))] },
                interpolating with { Points = [p35, p60, new(Rad(90), Rad(59))] },
                interpolating with { Points = [new(-Rad(10), -Rad(12)), p35, p60] },
                interpolating with { Points = [p35, new(Rad(60), -Rad(62))] },
                interpolating with { Points = [] }, interpolating with { Points = default }
            })
                Bad(Springback.Evaluate(input with { Profile = invalid, TargetReleasedRad = p35.ReleasedRad }), "BC-012");
        });

        Case("NF-05 springback invalid target, sample angles or radius", () =>
        {
            foreach (var v in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity, 0, Math.PI, -Math.PI })
            {
                Bad(Springback.Evaluate(input with { TargetReleasedRad = v }), "BC-003");
                Bad(Springback.Evaluate(input with { Profile = interpolating with { Points = [p35, p60, new(v, Rad(90))] }}), "BC-003");
                Bad(Springback.Evaluate(input with { Profile = interpolating with { Points = [p35, p60, new(Rad(90), v)] }}), "BC-003");
            }
            foreach (var v in new[] { double.NaN, double.PositiveInfinity, -1d })
                Bad(Springback.Evaluate(input with { Scope = scope with { RadiusMm = v } }), "BC-003");
        });

        Case("13-01 method records include units, version, limits, source and independent fixture", () =>
        {
            var methods = new[]
            {
                SheetBend.Calculate(Bend(Sheet)).Method, SheetBend.Calculate(Bend(Sheet, null, 4.398229715)).Method,
                SheetBend.Calculate(Bend(Sheet, null, null, 3.601770285)).Method,
                SheetBend.Calibrate(new(Sheet, 96, true)).Method, RoundTube.Estimate(new(38.1, 1.65, 76.2)).Method,
                RoundTube.MeasureOvality(new(38.1, new("A", 38.7), new("A", 37.6))).Method, Springback.Evaluate(input).Method
            };
            Require(CalculationMethods.All.SequenceEqual(methods), "catalog and engine disagree");
            Require(methods.Select(m => m.Id).Distinct().Count() == methods.Length, "duplicate method identifier");
            foreach (var m in methods)
                Require(new[] { m.Id, m.Name, m.Version, m.Inputs, m.Outputs, m.Formula, m.Source, m.Applicability,
                    m.Verification, m.ReferenceCase }.All(s => !string.IsNullOrWhiteSpace(s)), "incomplete method metadata");
        });
    }
}
