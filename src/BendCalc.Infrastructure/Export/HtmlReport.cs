using System.Globalization;
using System.Net;
using System.Text;

namespace BendCalc.Infrastructure.Export;

public sealed record ReportIdentity(string Designation, string PartName, string Variant, string Author, string Reviewer);
public sealed record ReportItem(string Name, string Value);
public sealed record ReportMethod(string Name, string Version, string Source, string Applicability);
public enum ReportSegmentRole { Axis, Boundary, Dimension, Auxiliary }
public sealed record ReportSegment(double StartX, double StartY, double EndX, double EndY,
    double? RadiusMm, double? CentreX, double? CentreY, double SweepRadians, string Label)
{
    public ReportSegmentRole Role { get; init; } = ReportSegmentRole.Axis;
    public void EnsureValid()
    {
        if (!Enum.IsDefined(Role) || !double.IsFinite(StartX) || !double.IsFinite(StartY) ||
            !double.IsFinite(EndX) || !double.IsFinite(EndY))
            throw new ArgumentException("Некорректные координаты элемента эскиза.");
        if (RadiusMm is not double r)
        {
            if (CentreX is not null || CentreY is not null || SweepRadians != 0)
                throw new ArgumentException("Прямой элемент содержит параметры дуги.");
            return;
        }
        if (!double.IsFinite(r) || r <= 0 || CentreX is not double cx || CentreY is not double cy ||
            !double.IsFinite(cx) || !double.IsFinite(cy) || !double.IsFinite(SweepRadians) ||
            Math.Abs(SweepRadians) > Math.Tau || SweepRadians == 0)
            throw new ArgumentException("Недопустимая дуга эскиза.");
        var x = StartX-cx; var y = StartY-cy;
        var (sin,cos) = Math.Abs(SweepRadians) == Math.Tau ? (0d,1d) : Math.SinCos(SweepRadians);
        var expectedX = x*cos-y*sin; var expectedY = x*sin+y*cos;
        var e0 = Math.Abs(double.Hypot(x,y)-r);
        var error = double.Hypot((EndX-cx)-expectedX,(EndY-cy)-expectedY);
        var tolerance = Math.Max(1e-8,r*1e-10);
        if (!double.IsFinite(e0) || !double.IsFinite(error) || e0>tolerance || error>tolerance)
            throw new ArgumentException("Центр, радиус, угол и концы дуги эскиза несовместимы.");
    }
    public static ReportSegment Line(double x1, double y1, double x2, double y2, string label = "") =>
        new(x1, y1, x2, y2, null, null, null, 0, label);
    public static ReportSegment Arc(double x1, double y1, double x2, double y2, double radius,
        double cx, double cy, double radians, string label = "") => new(x1,y1,x2,y2,radius,cx,cy,radians,label);
}
public sealed record ReportMarker(double X, double Y, string Text);
public sealed record ReportSketch(double MinX, double MinY, double MaxX, double MaxY, IReadOnlyList<ReportSegment> Segments)
{
    public IReadOnlyList<ReportMarker> Markers { get; init; } = [];
    public string? ProjectionNote { get; init; }
}
public sealed record CalculationReport(ReportIdentity Identity, string Status, DateTimeOffset Date, string AppVersion,
    ReportSketch? Sketch, IReadOnlyList<ReportItem> Inputs, ReportMethod Method, IReadOnlyList<ReportItem> Breakdown,
    IReadOnlyList<ReportItem> Results, IReadOnlyList<ReportItem> Diagnostics)
{
    public IReadOnlyList<ReportItem> Mass { get; init; } = [];
    public string? ResultsTitle { get; init; }
    public string? SketchUnavailableNote { get; init; }

    /// <summary>Require a complete presentation snapshot before viewing or rendering a saved report.</summary>
    public void EnsureValid()
    {
        if(Identity is not { Designation:not null,PartName:not null,Variant:not null,Author:not null,Reviewer:not null } ||
           Method is not { Name:not null,Version:not null,Source:not null,Applicability:not null } ||
           string.IsNullOrWhiteSpace(Status) || AppVersion is null || Date==default ||
           ResultsTitle is {Length:>64} || SketchUnavailableNote is {Length:>75})
            throw new ArgumentException("Реквизиты отчёта отсутствуют или повреждены.");
        foreach(var table in new[]{Inputs,Breakdown,Results,Diagnostics,Mass})
            if(table is null || table.Count>10_000 || table.Any(row=>row is not { Name:not null,Value:not null }))
                throw new ArgumentException("Таблица отчёта отсутствует, слишком велика или содержит повреждённую строку.");
        if(Sketch is not { } s) return;
        if(s.Segments is null || s.Segments.Count is <1 or >20_000 || s.Markers is null || s.Markers.Count>512 ||
           !double.IsFinite(s.MinX) || !double.IsFinite(s.MinY) || !double.IsFinite(s.MaxX) || !double.IsFinite(s.MaxY) ||
           s.MinX>s.MaxX || s.MinY>s.MaxY || (s.MinX==s.MaxX && s.MinY==s.MaxY) ||
           s.Markers.Any(m=>m is null || m.Text is null || !double.IsFinite(m.X) || !double.IsFinite(m.Y)))
            throw new ArgumentException("Состав эскиза или координаты меток повреждены.");
        foreach(var line in s.Segments)
        {
            if(line is null || line.Label is null) throw new ArgumentException("Отсутствует элемент или метка эскиза.");
            line.EnsureValid();
        }
    }
}

/// <summary>Static, self-contained printable HTML. Supplied strings are never treated as markup.</summary>
public static class HtmlReport
{
    private const double MaxCoordinate = 1e12;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public static string Render(CalculationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        report.EnsureValid();
        var r = report;
        var b = new StringBuilder();
        b.Append("""
            <!doctype html><html lang="ru"><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <meta name="viewport" content="width=device-width,initial-scale=1"><title>Расчёт BendCalc</title>
            <style>
            :root{color-scheme:light}body{font:15px/1.5 system-ui,sans-serif;color:#182335;max-width:56rem;margin:2rem auto;padding:0 1rem}
            h1,h2{line-height:1.25}h2{break-after:avoid}figure{margin:0;break-inside:avoid}
            table{border-collapse:collapse;width:100%;table-layout:fixed}tr{break-inside:avoid}td,th{text-align:left;vertical-align:top;border-bottom:1px solid #cdd5df;padding:.45rem;overflow-wrap:anywhere}
            td:first-child{width:36%;font-weight:550}.status{border:2px solid #55718b;padding:.5rem 1rem;font-weight:700}
            svg{width:100%;height:auto;max-height:22rem;border:1px solid #cdd5df}figcaption{font-size:.9rem}
            @media print{body{margin:0;padding:0;color:#111} @page{size:A4;margin:14mm}}
            </style></head><body><main><h1>Расчёт заготовки BendCalc</h1>
            """);
        b.Append("<p class=\"status\">").Append(E(r.Status)).Append("</p>");
        Table(b, "Деталь", [new("Обозначение",r.Identity.Designation),new("Наименование",r.Identity.PartName),new("Исполнение",r.Identity.Variant)]);
        b.Append("<h2>Эскиз</h2>");
        if (r.Sketch is null) b.Append("<p>").Append(E(r.SketchUnavailableNote ??
            "Эскиз недоступен для текущего состояния расчёта.")).Append("</p>");
        else Draw(b, r.Sketch);
        Table(b, "Исходные параметры и размерные базы", r.Inputs);
        Table(b, "Методика", [new("Название",r.Method.Name),new("Версия",r.Method.Version),new("Источник",r.Method.Source),new("Применимость",r.Method.Applicability)]);
        Table(b, "Формулы и состав расчёта", r.Breakdown);
        Table(b, r.ResultsTitle??"Длины и припуски", r.Results);
        Table(b, "Масса и плотность", r.Mass);
        Table(b, "Диагностика и допущения", r.Diagnostics);
        Table(b, "Реквизиты расчёта", [new("Дата", r.Date.ToString("yyyy-MM-dd HH:mm:ss zzz",Invariant)),
            new("Версия BendCalc",r.AppVersion),new("Автор",r.Identity.Author),new("Проверяющий",r.Identity.Reviewer)]);
        b.Append("</main></body></html>");
        return b.ToString();
    }

    public static void WriteNew(string path, string html)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(html);
        var target = Path.GetFullPath(path);
        var extension = Path.GetExtension(target).ToLowerInvariant();
        if (extension is not (".html" or ".htm")) throw new ArgumentException("Ожидалось расширение .html.",nameof(path));
        var temp = Path.Combine(Path.GetDirectoryName(target)!, "." + Guid.NewGuid().ToString("N") + ".html.tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new StreamWriter(file, new UTF8Encoding(false,true),leaveOpen:true)) writer.Write(html);
                file.Flush(flushToDisk:true);
            }
            File.Move(temp,target,overwrite:false);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }

    private static void Table(StringBuilder b, string name, IReadOnlyList<ReportItem> items)
    {
        if (items.Count > 10_000) throw new ArgumentException("Превышено число строк раздела отчёта.");
        b.Append("<h2>").Append(E(name)).Append("</h2>");
        if (items.Count == 0) { b.Append("<p>Нет данных.</p>"); return; }
        b.Append("<table><tbody>");
        foreach (var item in items)
            b.Append("<tr><td>").Append(E(item.Name)).Append("</td><td>").Append(E(item.Value).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal)).Append("</td></tr>");
        b.Append("</tbody></table>");
    }

    private static void Draw(StringBuilder b, ReportSketch sketch)
    {
        foreach (var n in new[]{sketch.MinX,sketch.MinY,sketch.MaxX,sketch.MaxY}) _ = F(n);
        if (sketch.MaxX < sketch.MinX || sketch.MaxY < sketch.MinY || sketch.Segments.Count is <1 or >20_000)
            throw new ArgumentException("Недопустимый эскиз отчёта.");
        var w = sketch.MaxX-sketch.MinX; var h = sketch.MaxY-sketch.MinY;
        var padding = Math.Max(0.1,Math.Max(w,h)*0.05);
        b.Append($"""<figure><svg role="img" aria-label="Аналитический эскиз в миллиметрах" viewBox="{F(sketch.MinX-padding)} {F(-sketch.MaxY-padding)} {F(w+2*padding)} {F(h+2*padding)}" xmlns="http://www.w3.org/2000/svg"><g transform="scale(1,-1)" fill="none" stroke="#173961" stroke-width="1.2">""");
        foreach(var s in sketch.Segments)
        {
            s.EnsureValid();
            var style = s.Role switch
            {
                ReportSegmentRole.Axis => """stroke="#52708b" stroke-dasharray="6 3 1 3" """,
                ReportSegmentRole.Boundary => """stroke="#173961" """,
                ReportSegmentRole.Dimension => """stroke="#30495e" stroke-width="0.8" """,
                ReportSegmentRole.Auxiliary => """stroke="#697785" stroke-width="0.8" stroke-dasharray="2 3" """,
                _ => throw new ArgumentException("Недопустимый тип элемента эскиза.")
            };
            b.Append($"""<path vector-effect="non-scaling-stroke" {style}d="M {F(s.StartX)} {F(s.StartY)} """);
            if (s.RadiusMm is double radius)
            {
                if (radius <= 0 || !double.IsFinite(s.SweepRadians) || Math.Abs(s.SweepRadians) > Math.Tau || s.SweepRadians == 0)
                    throw new ArgumentException("Недопустимая дуга эскиза.");
                var sweep=s.SweepRadians>0?1:0;
                if (Math.Abs(s.SweepRadians) == Math.Tau)
                {
                    var x=s.CentreX ?? throw new ArgumentException("Отсутствует центр окружности.");
                    var y=s.CentreY ?? throw new ArgumentException("Отсутствует центр окружности.");
                    b.Append($"A {F(radius)} {F(radius)} 0 0 {sweep} {F(2*x-s.StartX)} {F(2*y-s.StartY)} ");
                }
                b.Append($"A {F(radius)} {F(radius)} 0 {(Math.Abs(s.SweepRadians)>Math.PI && Math.Abs(s.SweepRadians)!=Math.Tau?1:0)} {sweep} {F(s.EndX)} {F(s.EndY)}");
            }
            else b.Append($"L {F(s.EndX)} {F(s.EndY)}");
            b.Append("\"><title>").Append(E(s.Label)).Append("</title></path>");
        }
        b.Append("</g>");
        if (sketch.Markers.Count > 512) throw new ArgumentException("Слишком много отметок эскиза.");
        var labelSize = F(Math.Max(0.12, Math.Max(w,h)/35));
        foreach (var marker in sketch.Markers)
            b.Append($"<text x=\"{F(marker.X)}\" y=\"{F(-marker.Y)}\" font-size=\"{labelSize}\" fill=\"#182335\">{E(marker.Text)}</text>");
        b.Append("</svg><figcaption>").Append(E(sketch.ProjectionNote ??
            "Контрольная схема. Размеры в разделе исходных параметров, единицы — согласно расчёту.")).Append("</figcaption></figure>");
    }

    private static string E(string? value)
    {
        if (value is { Length: > 32_767 }) throw new ArgumentException("Текст отчёта слишком длинный.");
        return WebUtility.HtmlEncode(value ?? "");
    }
    private static string F(double n)
    {
        if (!double.IsFinite(n) || Math.Abs(n)>4*MaxCoordinate) throw new ArgumentException("Координата эскиза вне диапазона.");
        return n.ToString("G17",Invariant);
    }
}
