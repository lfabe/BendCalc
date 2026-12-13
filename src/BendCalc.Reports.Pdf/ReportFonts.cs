using System.Globalization;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace BendCalc.Reports.Pdf;

internal sealed class ReportFonts : IFontResolver
{
    internal const string Text = "BendCalc.Text";
    internal const string MathFace = "BendCalc.Math";
    internal const string Symbols = "BendCalc.Symbols";

    public static void Register()
    {
        GlobalFontSettings.FontResolver ??= new ReportFonts();
        if (GlobalFontSettings.FontResolver is not ReportFonts)
            throw new InvalidOperationException("PDFsharp уже использует другой источник шрифтов. Экспорт со встроенными шрифтами недоступен.");
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
        familyName switch
        {
            Text => new FontResolverInfo(isBold ? "NotoSans-Bold" : "NotoSans-Regular"),
            MathFace => new FontResolverInfo("NotoSansMath-Regular"),
            Symbols => new FontResolverInfo("NotoSansSymbols-Regular"),
            _ => null
        };

    public byte[] GetFont(string faceName)
    {
        using var stream = typeof(ReportFonts).Assembly.GetManifestResourceStream($"BendCalc.Reports.Pdf.Fonts.{faceName}.ttf")
            ?? throw new InvalidOperationException($"Не удалось открыть встроенный шрифт {faceName}.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }
}

internal readonly record struct FontStyle(double Size, bool Bold = false);

/// <summary>Measure and draw the same Unicode runs. No system-font substitutions or .notdef squares.</summary>
internal sealed class ReportText
{
    private readonly Dictionary<(string, FontStyle), XFont> _fonts = [];
    private readonly Dictionary<(Rune, FontStyle), (XFont Font, double Advance)> _metrics = [];
    private int _remaining = 2_000_000;

    public string Field(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 32_767 || (_remaining -= value.Length) < 0)
            throw new ArgumentException("Слишком большой объём текста в расчётном листе.");
        return value.ReplaceLineEndings("\n").Replace("\t", "    ", StringComparison.Ordinal).Normalize();
    }

    private XFont Font(string face, FontStyle style)
    {
        if (!_fonts.TryGetValue((face, style), out var font))
        {
            font = new XFont(face, style.Size, style.Bold ? XFontStyleEx.Bold : XFontStyleEx.Regular,
                new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset));
            _fonts[(face, style)] = font;
        }
        return font;
    }

    private (XFont Font, double Advance) Metric(XGraphics g, Rune rune, FontStyle style)
    {
        if (_metrics.TryGetValue((rune, style), out var result)) return result;
        if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format)
            throw new ArgumentException($"В тексте отчёта обнаружен управляющий символ U+{rune.Value:X4}.");
        var font = Font(ReportFonts.Text, style);
        var fallback = style with { Bold = false };
        if (GlyphHelper.GlyphIndexFromCodePoint(rune.Value, font) == 0)
            font = Font(ReportFonts.MathFace, fallback);
        if (GlyphHelper.GlyphIndexFromCodePoint(rune.Value, font) == 0)
            font = Font(ReportFonts.Symbols, fallback);
        if (GlyphHelper.GlyphIndexFromCodePoint(rune.Value, font) == 0)
            throw new ArgumentException($"Символ U+{rune.Value:X4} отсутствует во встроенных шрифтах PDF. Замените его или выберите HTML.");
        return _metrics[(rune, style)] = (font, g.MeasureString(rune.ToString(), font).Width);
    }

    public double Width(XGraphics g, ReadOnlySpan<char> line, FontStyle style)
    {
        var width = 0d;
        foreach (var rune in line.EnumerateRunes())
            width += Metric(g, rune, style).Advance;
        return width;
    }

    public void Draw(XGraphics g, string line, FontStyle style, XBrush brush, double x, double baseline)
    {
        XFont? current = null;
        var start = 0;
        var index = 0;
        var advance = 0d;
        foreach (var rune in line.EnumerateRunes())
        {
            var metric = Metric(g, rune, style);
            if (current != null && metric.Font != current)
            {
                g.DrawString(line[start..index], current, brush, x, baseline, XStringFormats.BaseLineLeft);
                x += advance;
                start = index;
                advance = 0;
            }
            current = metric.Font;
            index += rune.Utf16SequenceLength;
            advance += metric.Advance;
        }
        if (current != null) g.DrawString(line[start..], current, brush, x, baseline, XStringFormats.BaseLineLeft);
    }

    public List<string> Wrap(XGraphics g, string value, FontStyle style, double width)
    {
        List<string> lines = [];
        foreach (var part in value.Split('\n'))
        {
            if (part.Length == 0) { lines.Add(""); continue; }
            var start = 0;
            while (start < part.Length)
            {
                var end = start;
                var lastSpace = -1;
                var available = width - 1; // reserve room for PDF font-width rounding
                while (end < part.Length)
                {
                    var length = StringInfo.GetNextTextElementLength(part.AsSpan(end));
                    var advance = Width(g, part.AsSpan(end, length), style);
                    if (advance > available) break;
                    available -= advance;
                    if (part[end] == ' ') lastSpace = end;
                    end += length;
                }
                if (end == start)
                    throw new ArgumentException("Сочетание символов не помещается в строку отчёта.");
                if (end < part.Length && part[end] != ' ' && lastSpace > start) end = lastSpace;
                lines.Add(part[start..end].TrimEnd(' '));
                start = end;
                while (start < part.Length && part[start] == ' ') start++;
            }
        }
        return lines;
    }
}
