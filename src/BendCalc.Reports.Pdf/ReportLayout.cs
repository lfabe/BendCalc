using System.Globalization;
using BendCalc.Infrastructure.Export;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace BendCalc.Reports.Pdf;

internal static class Paper
{
    public static readonly XColor Ink = XColor.FromArgb(21, 38, 51);
    public static readonly XColor Accent = XColor.FromArgb(0, 85, 85);
    public static readonly XColor Muted = XColor.FromArgb(58, 78, 93);
    public static readonly XColor Rule = XColor.FromArgb(173, 189, 195);
    public static readonly XBrush Text = new XSolidBrush(Ink);
    public static readonly XBrush Heading = new XSolidBrush(Accent);
    public static readonly XBrush Secondary = new XSolidBrush(Muted);
    public static readonly XBrush Highlight = new XSolidBrush(XColor.FromArgb(233, 242, 241));
    public static readonly XPen Grid = new(Rule, .55);
    public static readonly FontStyle Small = new(8.5);
    public static readonly FontStyle Label = new(9, true);
}

internal sealed class ReportLayout(PdfDocument document, CalculationReport report) : IDisposable
{
    private const double Margin = 40;
    private const double KeyWidth = 166;
    private const double Step = 14.25;
    private const double Padding = 8;
    private const double HeadingHeight = 25;
    private static readonly FontStyle Body = new(10.25);
    private static readonly FontStyle Key = new(9.75, true);
    private static readonly FontStyle Status = new(11, true);
    private readonly ReportText _text = new();
    private readonly string _date = report.Date.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
    private XGraphics? _canvas;
    private XGraphics G => _canvas ?? throw new InvalidOperationException();
    private double _width;
    private double _cursor;
    private double _start;
    private double _bottom;
    private List<string>? _status;
    private string? _designation;

    public void Dispose() => _canvas?.Dispose();

    public void Draw()
    {
        NewPage();
        var identity = report.Identity;
        Table(1, "Деталь", [new("Обозначение", identity.Designation), new("Наименование", identity.PartName),
            new("Исполнение", identity.Variant)]);
        if (report.Sketch is { } sketch) Sketch(sketch);
        else Table(2,"Эскиз",[],report.SketchUnavailableNote??"Для этого состояния расчёта эскиз недоступен.");
        Table(3, "Исходные параметры и размерные базы", report.Inputs);
        Table(4, "Методика", [new("Название", report.Method.Name), new("Версия", report.Method.Version),
            new("Источник", report.Method.Source), new("Применимость", report.Method.Applicability)]);
        Table(5, "Формулы и состав расчёта", report.Breakdown);
        Table(6,report.ResultsTitle??"Длины, поправки и припуски",report.Results);
        Table(7, "Масса и плотность", report.Mass, "Данные о массе и плотности не представлены.");
        Table(8, "Диагностика и допущения", report.Diagnostics, "Сообщений и допущений нет.");
        Table(9, "Реквизиты расчёта", [new("Дата", _date), new("Версия BendCalc", report.AppVersion),
            new("Автор", identity.Author), new("Проверяющий", identity.Reviewer)]);
        _canvas!.Dispose();
        _canvas = null;
        // The final page count is known only after long table rows have been split.
        for (var i = 0; i < document.PageCount; i++)
        {
            var page = document.Pages[i];
            using var footer = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var y = page.Height.Point - 34;
            footer.DrawLine(Paper.Grid, Margin, y - 15, Margin + _width, y - 15);
            _text.Draw(footer, "BendCalc   /   " + _date, Paper.Small, Paper.Secondary, Margin, y);
            var number = FormattableString.Invariant($"Лист {i + 1} / {document.PageCount}");
            _text.Draw(footer, number, Paper.Label, Paper.Text,
                Margin + _width - _text.Width(footer, number, Paper.Label), y);
        }
    }

    private void NewPage()
    {
        if (document.PageCount >= 512)
            throw new ArgumentException("Более 512 листов PDF. Разделите отчёт на несколько документов.");
        _canvas?.Dispose();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        _canvas = XGraphics.FromPdfPage(page);
        _width = page.Width.Point - 2 * Margin;
        _bottom = page.Height.Point - 58;

        _text.Draw(G, "BendCalc", new(16, true), Paper.Heading, Margin, 47);
        _text.Draw(G, "Расчёт заготовки", new(12, true), Paper.Text, Margin + 95, 47);
        _designation ??= _text.Field(report.Identity.Designation);
        if (!_designation.Contains('\n') && _text.Width(G, _designation, Paper.Label) < _width - 230)
            _text.Draw(G, _designation, Paper.Label, Paper.Secondary,
                Margin + _width - _text.Width(G, _designation, Paper.Label), 46);

        _status ??= _text.Wrap(G, _text.Field(report.Status), Status, _width - 24);
        if (_status.Count > 4) throw new ArgumentException("Статус расчёта занимает более четырёх строк. Подробности приведите в диагностике.");
        var height = _status.Count * 15 + 12;
        G.DrawRectangle(Paper.Highlight, Margin, 60, _width, height);
        G.DrawRectangle(Paper.Heading, Margin, 60, 3, height);
        for (var i = 0; i < _status.Count; i++)
            _text.Draw(G, _status[i], Status, Paper.Text, Margin + 12, 77 + 15 * i);
        _cursor = _start = 60 + height + 13;
    }

    private void Section(int number, string title, bool continuation = false)
    {
        _text.Draw(G, number.ToString("00", CultureInfo.InvariantCulture), new(11, true), Paper.Heading, Margin, _cursor + 15);
        _text.Draw(G, continuation ? title + "  (продолжение)" : title, new(12, true), Paper.Text, Margin + 27, _cursor + 15);
        _cursor += HeadingHeight;
        G.DrawLine(new XPen(Paper.Accent, .85), Margin, _cursor, Margin + _width, _cursor);
    }

    private void Sketch(ReportSketch sketch)
    {
        const double height = 213;
        var caption=_text.Wrap(G,_text.Field(sketch.ProjectionNote ??
            "Размеры в мм. Схема не в масштабе. Значения и размерные базы приведены ниже."),Paper.Small,_width);
        if(caption.Count>6) throw new ArgumentException("Подпись к эскизу занимает более шести строк.");
        var captionHeight=12+11*caption.Count;
        if (_cursor + HeadingHeight + height + captionHeight > _bottom) NewPage();
        Section(2, "Эскиз");
        var legend = SketchRenderer.Draw(G, _text, sketch, new(Margin, _cursor, _width, height));
        _cursor += height;
        for(var i=0;i<caption.Count;i++) _text.Draw(G,caption[i],Paper.Small,Paper.Secondary,Margin,_cursor+12+11*i);
        _cursor += captionHeight;
        if (legend.Count > 0) Table(2, "Обозначения на эскизе", legend);
    }

    private sealed record Row(List<string> Keys, List<string> Values)
    {
        public int Count => Math.Max(Keys.Count, Values.Count);
        public double Height => Count * Step + Padding;
    }

    private void Table(int number, string title, IReadOnlyList<ReportItem> items, string empty = "Нет данных.")
    {
        if (items.Count > 10_000) throw new ArgumentException("Раздел отчёта содержит более 10 000 строк.");
        var rows = items.Select(item => new Row(
            _text.Wrap(G, _text.Field(item.Name), Key, KeyWidth - 14),
            _text.Wrap(G, _text.Field(item.Value), Body, _width - KeyWidth - 12))).ToList();
        var capacity = _bottom - _start - HeadingHeight;
        var whole = rows.Sum(r => r.Height);
        var keep = rows.Count == 0 ? 24 : whole < 220 ? whole : Math.Min(rows[0].Height, capacity);
        if (_cursor + HeadingHeight + keep > _bottom && _cursor > _start) NewPage();
        Section(number, title);
        if (rows.Count == 0)
        {
            _text.Draw(G, empty, Body, Paper.Secondary, Margin + 4, _cursor + 16);
            _cursor += 24;
        }
        foreach (var row in rows)
        {
            if (row.Height <= capacity && _cursor + row.Height > _bottom) Continue();
            for (var line = 0; line < row.Count;)
            {
                var available = (int)Math.Floor((_bottom - _cursor - Padding) / Step);
                if (available <= 0 || available == 1 && row.Count - line > 1) { Continue(); continue; }
                var take = Math.Min(available, row.Count - line);
                if (take > 2 && row.Count - line == take + 1) take--;
                DrawLines(row, line, take, number);
                line += take;
                if (line < row.Count) Continue();
            }
        }
        _cursor += 10;

        void Continue()
        {
            NewPage();
            Section(number, title, true);
        }
    }

    private void DrawLines(Row row, int start, int count, int section)
    {
        var height = count * Step + Padding;
        if (section == 6) G.DrawRectangle(Paper.Highlight, Margin, _cursor, _width, height);
        for (var i = 0; i < count; i++)
        {
            var y = _cursor + 15 + i * Step;
            var pos = start + i;
            if (pos < row.Keys.Count) _text.Draw(G, row.Keys[pos], Key, Paper.Secondary, Margin + 4, y);
            else if (i == 0 && start > 0)
                _text.Draw(G, row.Keys.Count == 1 ? row.Keys[0] : "Продолжение", Key, Paper.Secondary, Margin + 4, y);
            if (pos < row.Values.Count)
                _text.Draw(G, row.Values[pos], Body, Paper.Text, Margin + KeyWidth + 6, y);
        }
        _cursor += height;
        G.DrawLine(Paper.Grid, Margin, _cursor, Margin + _width, _cursor);
    }
}
