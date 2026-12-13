namespace BendCalc.Calculations;

/// <summary>
/// Numerical guards in the units of each affected result. Error budgets are not production
/// tolerances: they never move an endpoint, authorise a negative straight or round a station.
/// </summary>
internal static class SheetPrecision
{
    // Spacing above 1. The factor eight budgets the elementary function and product, or
    // the two abscissa differences, division, ordinate difference and fused multiply-add.
    // Always scale this guard by the operands, never by their possibly tiny difference.
    private const double EightSpacings = 8 * 2.220446049250313080847263336181640625e-16;

    // For a finite rounded sum, (a+b)exact = sum + Tail(a,b,sum), without a sign assumption.
    internal static double Tail(double a, double b, double sum)
    {
        var part = sum - a;
        return (a - (sum - part)) + (b - part);
    }

    internal static double InterpolationError(double first, double second) =>
        EightSpacings * Math.Abs(first) + EightSpacings * Math.Abs(second);

    internal static bool KnownLength(double length, double error, bool requireSign = true) =>
        double.IsFinite(length) && double.IsFinite(error) &&
        (error == 0 || ((!requireSign || Math.Abs(length) > error) &&
            error <= Math.Max(1e-6, 1e-10 * Math.Abs(length))));

    internal static double InverseError(double allowance, double allowanceError, double angle,
        double radius, double thickness) =>
        // Propagation through K=(BA/θ−Ri)/t. The physical length uncertainty is separate.
        allowanceError / angle / thickness + InterpolationError(allowance / angle, radius) / thickness;

    internal readonly record struct Setback(double Length, double Error)
    {
        internal static Setback For(double radius, double thickness, double turn)
        {
            var outer = radius + thickness;
            var tail = Math.Abs(Tail(radius, thickness, outer));
            var angle = Math.Abs(turn);
            // A nominal right angle is exact by convention. Keep the low part of the
            // radius sum: a rounded Ri+t is not proof that a cut lies at the tangent.
            if (angle == Math.PI / 2) return new(outer, tail);

            var tangent = Math.Tan(angle / 2);
            var length = outer * tangent;
            var error = tail * tangent + EightSpacings * length;
            return new(length, error);
        }
    }
}

