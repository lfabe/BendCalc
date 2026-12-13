using BendCalc.Calculations;

namespace BendCalc.Calculations.UnitTests;

internal static partial class Program
{
    private static void TubeTests()
    {
        var tube = new RoundTubeInput(38.1, 1.65, 76.2);
        var measured = new OvalityInput(38.1, new("Q1", 38.7), new("Q1", 37.6));

        Case("11-05/14-07 ADR-0001 G2 outer elongation and idealized thinning", () =>
        {
            var result = RoundTube.Estimate(tube);
            var e = Good(result);
            Near(2, e.RadiusToDiameter);
            Near(23.0909090909091, e.DiameterToThickness);
            Near(25, e.OuterElongationPercent);
            Near(1.32, e.EstimatedOuterWallMm);
            Near(20, e.EstimatedThinningPercent);
            Require(result.Method.Applicability.Contains("ширин") && result.Method.Applicability.Contains("объём"),
                "model must disclose both width and volume assumptions");
            Require(result.Method.Source.Contains("tubeformsolutions.com"), "missing tube method source");
        });

        Case("11-05 measured ovality uses nominal OD, not average of readings", () =>
        {
            var outcome = RoundTube.MeasureOvality(measured);
            Near(2.887139107612, Good(outcome).Percent);
            Near(0, Good(RoundTube.MeasureOvality(measured with { Minimum = measured.Maximum })).Percent);
            Near(5.5, Good(RoundTube.MeasureOvality(measured with { NominalOuterDiameterMm = 20 })).Percent);
            Require(outcome.Method.Id != RoundTube.Estimate(tube).Method.Id, "measured result conflated with estimate");
        });

        Case("11-05 no fictitious ovality without an ordered same-section pair", () =>
        {
            Bad(RoundTube.MeasureOvality(measured with { Minimum = null }), "BC-001");
            Bad(RoundTube.MeasureOvality(measured with { Maximum = null }), "BC-001");
            Bad(RoundTube.MeasureOvality(measured with { Minimum = new("Q2", 37.6) }), "BC-012");
            Bad(RoundTube.MeasureOvality(measured with { Minimum = new("", 37.6) }), "BC-012");
            Bad(RoundTube.MeasureOvality(measured with { Minimum = new("Q1", 0) }), "BC-002");
            Bad(RoundTube.MeasureOvality(measured with { Maximum = new("Q1", 37) }), "BC-012");
            Bad(RoundTube.MeasureOvality(measured with { NominalOuterDiameterMm = 0 }), "BC-002");
            Good(RoundTube.Estimate(tube)); // independent of optional diameter readings
        });

        Case("11-01/14-07 reject D<=2t, t<=0, R<=D/2 and non-finite inputs", () =>
        {
            foreach (var invalid in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1, 0 })
            {
                Bad(RoundTube.Estimate(tube with { NominalOuterDiameterMm = invalid }), "BC-002");
                Bad(RoundTube.Estimate(tube with { WallThicknessMm = invalid }), "BC-002");
                Bad(RoundTube.Estimate(tube with { CenterlineRadiusMm = invalid }), "BC-003");
                Bad(RoundTube.MeasureOvality(measured with { NominalOuterDiameterMm = invalid }), "BC-002");
                Bad(RoundTube.MeasureOvality(measured with { Minimum = new("Q1", invalid) }), "BC-002");
                Bad(RoundTube.MeasureOvality(measured with { Maximum = new("Q1", invalid) }), "BC-002");
            }
            Bad(RoundTube.Estimate(tube with { WallThicknessMm = 19.05 }), "BC-002");
            Bad(RoundTube.Estimate(tube with { WallThicknessMm = 19.06 }), "BC-002");
            Bad(RoundTube.Estimate(tube with { CenterlineRadiusMm = 19.05 }), "BC-003");
            Bad(RoundTube.Estimate(tube with { CenterlineRadiusMm = 19.04 }), "BC-003");
            Good(RoundTube.Estimate(tube with { CenterlineRadiusMm = double.BitIncrement(19.05) }));
        });

        Case("14-07 scale invariant R/D and D/t; percent independent of scale", () =>
        {
            foreach (var factor in new[] { .001, .5, 12.4, 200d, 1e6 })
            {
                var e = Good(RoundTube.Estimate(new(38.1 * factor, 1.65 * factor, 76.2 * factor)));
                Near(2, e.RadiusToDiameter);
                Near(23.0909090909091, e.DiameterToThickness);
                Near(1.32, e.EstimatedOuterWallMm / factor);
                Near(20, e.EstimatedThinningPercent);
                Near(2.887139107612, Good(RoundTube.MeasureOvality(new(38.1 * factor,
                    new("q", 38.7 * factor), new("q", 37.6 * factor)))).Percent);
            }
        });

        Case("NF-05 valid extreme scaling avoids unnecessary overflow in the doubled radius", () =>
        {
            var e = Good(RoundTube.Estimate(new(8e307, 2e306, 1.6e308)));
            Near(2, e.RadiusToDiameter);
            Near(40, e.DiameterToThickness);
            Near(.8, e.EstimatedOuterWallMm / 2e306);
            Near(20, e.EstimatedThinningPercent);
        });

        Case("NF-05 reject unrepresentable ratios or ovality", () =>
        {
            Bad(RoundTube.Estimate(tube with { WallThicknessMm = double.Epsilon }), "BC-013");
            Bad(RoundTube.MeasureOvality(measured with { NominalOuterDiameterMm = double.Epsilon }), "BC-013");
        });
    }
}
