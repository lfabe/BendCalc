using System.Globalization;
using System.Text.RegularExpressions;

namespace BendCalc.Desktop.Presentation;

/// <summary>Input is a draft until complete. No thousands separators or implicit defaults.</summary>
public static partial class Numbers
{
    public static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    [GeneratedRegex(@"^[+-]?(?:[0-9]+(?:[.,][0-9]+)?|[.,][0-9]+)(?:[eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPattern();

    public static double? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 64) return null;
        var text = raw.Trim();
        if (!DecimalPattern().IsMatch(text)) return null;
        if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            || !double.IsFinite(result)) return null;
        if (result == 0 && text.Split('e', 'E')[0].Any(c => c is >= '1' and <= '9')) return null;
        return result;
    }

    public static string Raw(double number) => number.ToString("R", Russian);
    public static string Display(double number, int digits = 4) =>
        number != 0 && (Math.Abs(number) < Math.Pow(10, -digits) || Math.Abs(number) >= 1e9)
            ? number.ToString("G7", Russian)
            : number.ToString("0." + new string('#', digits), Russian);
}
