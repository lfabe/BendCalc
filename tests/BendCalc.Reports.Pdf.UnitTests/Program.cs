using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;
using System.Text;

var report = new CalculationReport(
    new("СК.012.003", "Скоба симметричная", "02", "Конструктор", "Технолог"),
    "Расчёт с предупреждениями", new DateTimeOffset(2026, 12, 13, 13, 5, 42, TimeSpan.FromHours(3)), "1.0.0",
    new(0, -56, 92, 0, [
        ReportSegment.Line(0, 0, 0, -50, "S1"),
        ReportSegment.Arc(0, -50, 6, -56, 6, 6, -50, Math.PI / 2, "A1"),
        ReportSegment.Line(6, -56, 86, -56, "S2"),
        ReportSegment.Arc(86, -56, 92, -50, 6, 86, -50, Math.PI / 2, "A2"),
        ReportSegment.Line(92, -50, 92, 0, "S3")
    ]) { Markers = [new(0, -15, "H = 50"), new(46, -56, "B = 80"), new(92, -40, "Rвн = 3")] },
    [new("Сечение", "Пруток ⌀6 мм"), new("Прямые", "H = 50 мм, B = 80 мм. База: по касаниям."),
        new("Гибы", "2 × 90°, Rвн = 3 мм, Rоси = 6 мм")],
    new("Длина по осевой линии", "1.0", "Геометрия плоской оси: сумма прямых и дуг.",
        "Без учёта изменения сечения; радиус по оси постоянен в пределах каждой дуги."),
    [new("Прямые", "2 × 50 + 80 = 180 мм"), new("Дуги", "2 × 6 × π / 2 ≈ 18,85 мм"),
        new("Площадь", "π × 6² / 4 = 9π мм²")],
    [new("Длина по оси", "180 + 6π ≈ 198,85 мм"), new("Поправка", "Не задана"),
        new("Припуски", "По 1,5 мм на торец"), new("Длина заготовки", "183 + 6π ≈ 201,85 мм")],
    [new("BC-011", "Технологическая поправка не задана."), new("Допущение", "Постоянное круглое сечение.")])
{
    Mass = [new("Плотность", "7800 кг/м³"), new("Источник плотности", "Учебная запись MAT-QA"),
        new("Масса заготовки", "7800 × 9π × (183 + 6π) × 10⁻⁹ ≈ 0,044516 кг")]
};

var sketch = report.Sketch!;
var invalid = report with
{
    Status = "Недействительный расчёт. Только диагностика.",
    Sketch = null, Results = [], Mass = [], Breakdown = [],
    Diagnostics = [new("BC-004", "Недопустимый радиус. Проверьте размерную базу.")]
};
var partial = report with
{
    Status = "Частичный расчёт. Не использовать для раскроя.",
    Sketch = new(0, 0, 20, 20, [ReportSegment.Arc(20, 10, 20, 10, 10, 10, 10, -Math.Tau, "Контур")])
    {
        Markers = [new(0,10,"Отметка у границы"), new(0,10,"Вторая отметка на той же точке")]
    },
    Results = [new("Исключено", "Соединение")], Breakdown = [], Mass = [],
    Inputs = [new("Контур", "Кольцо, Rоси = 10 мм")], Diagnostics = [new("Статус", "Пример разметки неполного расчёта")]
};
var archive = report with
{
    Status = "Архивный результат. Требуется пересчёт.",
    Identity = report.Identity with { Designation = new string('Б', 350) + "КОНЕЦОБОЗНАЧЕНИЯ" },
    Sketch = new(-20, 0, 20, 40, [ReportSegment.Arc(0, 0, -20, 20, 20, 0, 20, 1.5 * Math.PI, "Дуга 270°")]),
    Diagnostics = [new("Проверка", "Старая версия. Не пересчитывалось.\r\nСтрока после переноса."),
        new("Замечания", string.Join(" ", Enumerable.Range(1, 1200).Select(i => "слово" + i))),
        new("Стоп", "Длинная строка завершена."), new("Формат", "√ π ² ≤ ≥ ≈ ∑ Δ β ↔ → − × ₁ ∠ ρ ⌀ ° №")],
    Results = [new("Текст", "=1+2 <b>строка</b> https://example.invalid/")],
    Inputs = [new("Дуга", "270°")], Breakdown = [], Mass = []
};
var layered = report with
{
    Status = "Расчёт по данным пользователя",
    Sketch = new(-3, -20, 74, 10, [
        ReportSegment.Line(0, 0, 60, 0, "S1"),
        ReportSegment.Line(0, 3, 60, 3, "left/S1") with { Role = ReportSegmentRole.Boundary },
        ReportSegment.Line(0, -3, 60, -3, "right/S1") with { Role = ReportSegmentRole.Boundary },
        ReportSegment.Line(0, 3, 0, -3, "cap/start") with { Role = ReportSegmentRole.Boundary },
        ReportSegment.Line(60, 3, 60, -3, "cap/end") with { Role = ReportSegmentRole.Boundary },
        ReportSegment.Line(0, -3, 0, -14) with { Role = ReportSegmentRole.Auxiliary },
        ReportSegment.Line(60, -3, 60, -14) with { Role = ReportSegmentRole.Auxiliary },
        ReportSegment.Line(0, -12, 60, -12, "Проекционный габарит") with { Role = ReportSegmentRole.Dimension }
    ])
    {
        Markers = [new(26,-15,"X 60 мм"), new(10,0,"Подпись, которая не помещается целиком возле короткого участка, перенесена в легенду.")]
    },
    Inputs = [new("Прямой участок", "60 мм")],
    Results = [new("Длина", "60 мм")], Mass = [], Breakdown = [], Diagnostics = []
};
CheckDocument(PdfReport.Render(layered));
Check(CheckDocument(PdfReport.Render(report)) <= 3, "Short report unexpectedly long");
Check(CheckDocument(PdfReport.Render(archive)) >= 4, "Long field was truncated");
CheckDocument(PdfReport.Render(invalid));
CheckDocument(PdfReport.Render(partial));
CheckDocument(PdfReport.Render(report with { Sketch = new(0, 0, 5, 0, [ReportSegment.Line(0,0,5,0)]) }));
CheckDocument(PdfReport.Render(report with { Sketch = new(1, 0, 1, 5, [ReportSegment.Line(1,0,1,5)]) }));
CheckDocument(PdfReport.Render(report with
{
    Sketch = new(0, 0, 5, 5, [ReportSegment.Arc(0,0,5,5,5,0,5,Math.PI/2)])
}));
Parallel.For(0, 4, _ => CheckDocument(PdfReport.Render(report)));

foreach (var bad in new ReportSketch[]
{
    sketch with { MinX = double.NaN },
    sketch with { Segments = [ReportSegment.Line(0, 0, 1, 0) with { Role = (ReportSegmentRole)42 }] },
    sketch with { MaxX = -1 },
    sketch with { Segments = [] },
    sketch with { Markers = [new(0, double.NaN, "M")] },
    sketch with { Markers = Enumerable.Repeat(new ReportMarker(5, 0, "M"), 513).ToList() },
    sketch with { Segments = [ReportSegment.Line(0, 0, double.PositiveInfinity, 0)] },
    sketch with { Segments = [ReportSegment.Line(0, 0, 0, 0)] },
    sketch with { Segments = [ReportSegment.Arc(0, 0, 20, 0, 10, 10, 0, 0)] },
    sketch with { Segments = [ReportSegment.Arc(0, 0, 20, 0, -10, 10, 0, Math.PI)] },
    sketch with { Segments = [ReportSegment.Arc(0, 0, 20, 0, 10, 10, 0, 7)] },
    sketch with { Segments = [ReportSegment.Arc(0, 0, 20, 0, 10, 10, 0, Math.PI / 2)] },
    new(0, 0, 20, 1, [ReportSegment.Arc(0, 0, 20, 0, 10, 10, 0, -Math.PI)])
})
    Reject<ArgumentException>(() => PdfReport.Render(report with { Sketch = bad }));
Reject<ArgumentNullException>(() => PdfReport.Render(null!));
Reject<ArgumentException>(() => PdfReport.Render(report with { Status = "  " }));
Reject<ArgumentException>(() => PdfReport.Render(report with { Inputs = [new("A", new string('x', 32768))] }));
Reject<ArgumentException>(() => PdfReport.Render(report with { Inputs = [new("A", "invalid\uD800")] }));
Reject<ArgumentException>(() => PdfReport.Render(report with { Inputs = [new("A", "unsupported\U0001F9EA")] }));
Reject<ArgumentException>(() => PdfReport.Render(report with
{
    Inputs = Enumerable.Repeat(new ReportItem("A", "B"), 10001).ToList()
}));

var temp = Directory.CreateTempSubdirectory("bendcalc-pdf-tests-");
try
{
    var path = Path.Combine(temp.FullName, "Скоба 01.PDF");
    PdfReport.WriteNew(path, report);
    var original = File.ReadAllBytes(path);
    CheckDocument(original);
    Reject<IOException>(() => PdfReport.WriteNew(path, invalid));
    Check(original.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "Existing file changed");
    Reject<ArgumentException>(() => PdfReport.WriteNew(path + ".html", report));
    Reject<ArgumentException>(() => PdfReport.WriteNew(path + ".pdf", report with { Status = "" }));
    Check(temp.GetFileSystemInfos().Length == 1, "Partial or temporary file left behind");
}
finally { temp.Delete(true); }

if (args is ["--samples", var output])
{
    Check(!Directory.Exists(output), "Choose a new sample directory");
    Directory.CreateDirectory(output);
    PdfReport.WriteNew(Path.Combine(output, "bracket.pdf"), report);
    PdfReport.WriteNew(Path.Combine(output, "archive.pdf"), archive);
    PdfReport.WriteNew(Path.Combine(output, "layered.pdf"), layered);
    PdfReport.WriteNew(Path.Combine(output, "invalid.pdf"), invalid);
    PdfReport.WriteNew(Path.Combine(output, "partial.pdf"), partial);
}
else if (args.Length > 0) throw new ArgumentException("Expected --samples <new-directory> or no arguments.");
Console.WriteLine("PASS PDF REQ-06-05/06: A4, fonts, sections, markers, status variants, pagination, validation, concurrency, atomic create.");
static void Check(bool ok, string reason)
{
    if (!ok) throw new Exception(reason);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}

static int CheckDocument(byte[] output)
{
    Check(output.AsSpan().StartsWith("%PDF-"u8), "PDF signature");
    using var stream = new MemoryStream(output, false);
    using var doc = PdfSharp.Pdf.IO.PdfReader.Open(stream, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
    Check(doc.PageCount > 0, "Empty PDF");
    foreach (var page in doc.Pages)
    {
        Check(Math.Abs(page.Width.Point - 595.28) < 0.5 && Math.Abs(page.Height.Point - 841.89) < 0.5, "Not A4 portrait");
        Check(page.Contents.Elements.Count > 0, "Empty page");
    }
    Check(string.IsNullOrEmpty(doc.Info.Author), "Unexpected PDF author metadata");
    var source = Encoding.Latin1.GetString(output);
    foreach (var expected in new[] { "/FontFile2", "/ToUnicode" })
        Check(source.Contains(expected, StringComparison.Ordinal), expected + " missing");
    foreach (var forbidden in new[] { "/JavaScript", "/OpenAction", "/Launch", "/URI", "/Subtype/Image" })
        Check(!source.Contains(forbidden, StringComparison.Ordinal), forbidden + " present");
    return doc.PageCount;
}
