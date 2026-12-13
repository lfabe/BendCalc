using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

/// <summary>Round tubing only. No process limits are inferred from the diameter ratios.</summary>
public static class RoundTube
{
    public static CalculationOutcome<TubeEstimate> Estimate(RoundTubeInput? input)
    {
        var method = CalculationMethods.TubeGeometry;
        CalculationOutcome<TubeEstimate> Reject(CalculationDiagnostic d) => CalculationOutcome<TubeEstimate>.Invalid(method, d);
        if (input is null) return Reject(Missing(nameof(RoundTubeInput)));
        var (d, t, r) = input;
        if (!Positive(d)) return Reject(Length(nameof(input.NominalOuterDiameterMm)));
        if (!Positive(t) || t >= d / 2) return Reject(Length(nameof(input.WallThicknessMm), "0 < t < D/2"));
        if (!Positive(r) || r <= d / 2) return Reject(Radius(nameof(input.CenterlineRadiusMm), "> D/2"));

        // At constant width and volume, wall thickness varies inversely with
        // the length of the outer strip. Form D/R before halving to avoid 2R overflow.
        var rd = r / d;
        var dt = d / t;
        var strain = (d / r) / 2;
        var wall = t / (1 + strain);
        var thinning = 100 * strain / (1 + strain);
        if (!Positive(rd) || !Positive(dt) || !Positive(strain) || !Positive(wall) || wall >= t ||
            !Positive(thinning) || thinning >= 100)
            return Reject(Arithmetic(nameof(TubeEstimate)));

        return CalculationOutcome<TubeEstimate>.Geometric(method, new(rd, dt, 100 * strain, wall, thinning));
    }

    public static CalculationOutcome<TubeOvality> MeasureOvality(OvalityInput? input)
    {
        var method = CalculationMethods.Ovality;
        CalculationOutcome<TubeOvality> Reject(CalculationDiagnostic d) => CalculationOutcome<TubeOvality>.Invalid(method, d);
        if (input is null) return Reject(Missing(nameof(OvalityInput)));
        var (d, max, min) = input;
        if (!Positive(d)) return Reject(Length(nameof(input.NominalOuterDiameterMm)));
        if (max is null) return Reject(Missing(nameof(input.Maximum)));
        if (min is null) return Reject(Missing(nameof(input.Minimum)));
        if (!Positive(max.DiameterMm)) return Reject(Length("Maximum.DiameterMm"));
        if (!Positive(min.DiameterMm)) return Reject(Length("Minimum.DiameterMm"));
        if (string.IsNullOrWhiteSpace(max.SectionId) || max.SectionId != min.SectionId)
            return Reject(Scope(nameof(max.SectionId), "Сечения замеров не указаны или различны.",
                "Внесите два диаметра в одном сечении одного образца."));
        if (max.DiameterMm < min.DiameterMm)
            return Reject(Scope(nameof(input.Maximum), "Dmax меньше Dmin.", "Проверьте порядок замеров."));

        var delta = max.DiameterMm - min.DiameterMm;
        var percent = 100 * (delta / d);
        if (!NonNegative(percent) || (delta > 0 && percent == 0))
            return Reject(Arithmetic(nameof(TubeOvality.Percent)));

        return CalculationOutcome<TubeOvality>.Geometric(method, new(percent));
    }
}
