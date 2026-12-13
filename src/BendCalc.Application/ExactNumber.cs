using System.Globalization;
using System.Numerics;

namespace BendCalc.Application;

/// <summary>Bounded exact rational operations. Round once, at the public Double result.</summary>
internal readonly record struct ExactNumber
{
    public BigInteger N { get; }
    public BigInteger D { get; }
    private const int MaxBits = 4096;
    private static readonly BigInteger WorkMagnitude = new(1_000_000_000_000L);
    private static readonly BigInteger SmallScale = BigInteger.Pow(2, 1022);
    private static readonly BigInteger OutputScale = new(1_000_000_000L);

    public ExactNumber(BigInteger n, BigInteger d)
    {
        if (d.Sign == 0) throw new ExpressionError("Деление на ноль.");
        if (n.Sign == 0) { N = 0; D = 1; return; }
        if (d.Sign < 0) { n = -n; d = -d; }
        var gcd = BigInteger.GreatestCommonDivisor(n, d);
        N = n / gcd; D = d / gcd;
        if (N.GetBitLength() > MaxBits || D.GetBitLength() > MaxBits)
            throw new ExpressionError("Выражение превышает предел точной арифметики.");
    }

    public static ExactNumber Integer(long value) => new(value, 1);

    public static ExactNumber Parse(string value)
    {
        int idx = value.IndexOfAny(['e', 'E']);
        var exponentText = idx < 0 ? "0" : value[(idx + 1)..];
        if (!int.TryParse(exponentText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var exponent) ||
            exponent is < -1000 or > 1000) throw new ExpressionError("Недопустимый порядок числа.");
        var significand = idx < 0 ? value : value[..idx];
        var dot = significand.IndexOf('.');
        if (significand.EndsWith('.')) throw new ExpressionError("После десятичного разделителя нужна цифра.");
        var scale = dot < 0 ? 0 : significand.Length - dot - 1;
        var digits = significand.Replace(".", "", StringComparison.Ordinal);
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit) || significand.Count(c => c == '.') > 1 ||
            !BigInteger.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            throw new ExpressionError("Неверная запись числа.");
        exponent -= scale;
        if (n.IsZero) return Integer(0);
        return exponent >= 0 ? new(n * BigInteger.Pow(10, exponent), 1) : new(n, BigInteger.Pow(10, -exponent));
    }

    public bool IsZero => N.IsZero;
    public ExactNumber Negate() => new(-N, D);
    public ExactNumber Add(ExactNumber other) => new(N * other.D + other.N * D, D * other.D);
    public ExactNumber Multiply(ExactNumber other) => new(N * other.N, D * other.D);
    public ExactNumber Divide(ExactNumber other) => new(N * other.D, D * other.N);
    public ExactNumber Bound()
    {
        var n = BigInteger.Abs(N);
        if (n > D * WorkMagnitude) throw new ExpressionError("Значение вне рабочего диапазона ±10¹².");
        if (!n.IsZero && n * SmallScale < D) throw new ExpressionError("Порядок числа слишком мал для надёжного расчёта.");
        return this;
    }

    public double ToCheckedDouble()
    {
        if (N.IsZero) return 0;
        var n = BigInteger.Abs(N);
        var e = (int)(n.GetBitLength() - D.GetBitLength());
        if ((e >= 0 && n < (D << e)) || (e < 0 && (n << -e) < D)) e--;
        var shift = 52 - e;
        var scaledN = shift >= 0 ? n << shift : n;
        var scaledD = shift < 0 ? D << -shift : D;
        var q = BigInteger.DivRem(scaledN, scaledD, out var rem);
        var twice = rem << 1;
        if (twice > scaledD || (twice == scaledD && !q.IsEven)) q++;
        var doubleAsRational = shift >= 0 ? new ExactNumber(q, BigInteger.One << shift) : new ExactNumber(q << -shift, 1);
        var exactError = BigInteger.Abs(doubleAsRational.N * D - n * doubleAsRational.D);
        if (exactError * OutputScale > D * doubleAsRational.D)
            throw new ExpressionError("Невозможно передать результат в расчёт без потери более 10⁻⁹ базовой единицы.");
        return N.Sign * Math.ScaleB((double)q, -shift);
    }
}

internal sealed class ExpressionError(string message) : Exception(message);
