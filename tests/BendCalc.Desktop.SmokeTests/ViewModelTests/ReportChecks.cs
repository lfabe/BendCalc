using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;

internal static partial class Program
{
    static void ReportChecks()
    {
        var w = new Workspace();
        var identity = new ReportIdentity("АБ.123", "Скоба <script>", "05", "Автор", "Проверяющий");
        var instant = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(3));
        var report = w.CreateReport(false, identity, instant);
        Check(report.Identity == identity && report.Date == instant && !w.IsDirty, "Report mutated the project");
        Check(report.Status.Contains("Геометрич") && !string.IsNullOrEmpty(report.AppVersion), "Missing status/version");
        Check(report.Sketch?.Segments.Count(x => x.Role == ReportSegmentRole.Axis) == 5
            && report.Sketch.Segments.Count(x => x.Role == ReportSegmentRole.Axis && x.RadiusMm == 6) == 2,
            "Report does not use analytic centerline data");
        Check(report.Sketch!.Segments.Any(x => x.Role == ReportSegmentRole.Boundary)
            && report.Sketch.Segments.Any(x => x.Role == ReportSegmentRole.Dimension)
            && report.Sketch.Markers.Count >= 2, "Report labels or dimensions missing");
        Check(report.Sketch.Segments.All(segment => segment.Role == ReportSegmentRole.Axis || segment.Label.Length == 0),
            "Helper strokes must not receive repeated text callouts");
        var html = HtmlReport.Render(report);
        static void Sample(CalculationReport view, string name)
        {
            if (Environment.GetEnvironmentVariable("BENDCALC_REPORT_ARTIFACTS") is not { Length: > 0 } dir) return;
            Directory.CreateDirectory(dir);
            HtmlReport.WriteNew(Path.Combine(dir, name + ".html"), HtmlReport.Render(view));
            PdfReport.WriteNew(Path.Combine(dir, name + ".pdf"), view);
        }
        Sample(report, "bracket");
        Check(html.Contains("198,84955592") && html.Contains("BC-010") && html.Contains("BC-011") &&
            html.Contains("АБ.123") && !html.Contains("<script>") && html.Contains("&lt;script&gt;"),
            "HTML report is incomplete or unsafe");
        Check(report.Results.Any(i => i.Name == "Технологическая поправка" && i.Value.Contains("Не учтена")),
            "Unspecified correction was printed as numeric zero");
        Check(report.Results.Any(i => i.Name == "Заготовка" && i.Value.Contains("198,84955592")), "Missing blank");
        Check(report.Method.Name.Contains("blank.additive") && report.Method.Version == w.Blank.Method.Version,
            "Method lost ID or version");
        w.RememberIdentity(identity, false);
        Check(w.ReportIdentityFor(false) == identity && w.IsDirty, "Identity not linked to project");
        w.Undo();
        Check(w.ReportIdentityFor(false).Author.Length == 0, "Undo identity");
        w.Redo();
        var dir = Directory.CreateTempSubdirectory("BendCalc-Report-");
        try
        {
            var key = Path.Combine(dir.FullName, "рабочий.bcproj");
            w.SaveAs(key);
            var opened = new Workspace();
            opened.Open(key);
            Check(opened.ReportIdentityFor(false) == identity, "Header not persisted");
            var output = Path.Combine(dir.FullName, "проверка.html");
            HtmlReport.WriteNew(output, html);
            Check(File.ReadAllText(output) == html, "Incorrect HTML write");
            var pdfPath = Path.Combine(dir.FullName, "лист.pdf");
            PdfReport.WriteNew(pdfPath, report);
            Check(File.ReadAllBytes(pdfPath).AsSpan().StartsWith("%PDF-"u8), "Not a PDF document");
            try { HtmlReport.WriteNew(output, "overwritten"); Check(false, "Overwrote a report"); }
            catch (IOException) { Check(File.ReadAllText(output) == html, "Existing report damaged"); }
        }
        finally { dir.Delete(recursive: true); }
        w.Blank.MaterialKey = "aurubis.cu-etp";
        w.Blank.AddAllowance();
        var a = w.Blank.Allowances[0];
        a.Id = "TOR-1"; a.Purpose = "Левый торец"; a.Operation = "Обработка"; a.Basis = "Документ"; a.Length = "1,5";
        report = w.CreateReport(false, identity, instant);
        Check(report.Mass.Any(x => x.Value.Contains("кг/м³")) && report.Mass.Any(x => x.Value.Contains("aurubis.cu-etp"))
              && report.Mass.Any(x => x.Value.StartsWith("https://")), "Missing density provenance");
        Check(report.Results.Any(x => x.Value.Contains("Левый торец")) &&
            report.Results.Any(x => x.Name == "Заготовка" && x.Value.Contains("200,34955592")), "Allowance excluded from result");
        a.Length = "1,";
        var badAllowance = w.CreateReport(false, identity, instant);
        Check(badAllowance.Status.Contains("Недейств") &&
            badAllowance.Inputs.Any(x => x.Name.Contains("TOR-1") && x.Value.Contains("1, мм")) &&
            badAllowance.Results.Any(x => x.Name == "Заготовка" && x.Value == "Нет результата"),
            "Invalid raw allowance missing or promoted to result");
        a.Length = "1,5";
        Check(w.BeginBatch(), "Cannot seed report batch");
        var row = w.Batch.Rows[0];
        row.Number = "04"; row.Designation = "П-04"; row.Name = "Скоба"; row.Note = "Проверить"; row.Quantity = "3";
        row.Edit("H", "B - 20 mm");
        var rowReport = w.CreateReport(true, identity, instant);
        Sample(rowReport, "row");
        Check(rowReport.Identity.Designation == "П-04" && rowReport.Identity.Variant == "04"
            && rowReport.Identity.Author == identity.Author, "Row reported as a different part");
        Check(rowReport.Inputs.Any(x => x.Value.Contains("B - 20 mm")) && rowReport.Inputs.Any(x => x.Value.Contains("Проверить"))
            && rowReport.Results.Any(x => x.Name == "Заготовка" && x.Value.Contains("220,34955592")), "Batch raw inputs or value missing");
        row.Edit("H", "H / 0");
        rowReport = w.CreateReport(true, identity, instant);
        Sample(rowReport, "row-invalid");
        Check(PdfReport.Render(rowReport).Length > 5000, "Diagnostic PDF failed");
        Check(rowReport.Status.Contains("Недейств") && rowReport.Sketch == null &&
            rowReport.Diagnostics.Any(d => d.Name.Contains("BC-009")) &&
            !HtmlReport.Render(rowReport).Contains("220,34955592"), "Bad row reused prior report");
        w.EditAsChain();
        w.Links[0].Included = false;
        report = w.CreateReport(false, identity, instant);
        Check(report.Status.Contains("Частич") && report.Results.Any(x => x.Name == "Заготовка" && x.Value == "Нет результата")
            && report.Breakdown.Any(x => x.Value.Contains("исключён")), "Partial result promoted to complete");
        w.NewDocument();
        w.Dimensions[0].Text = "";
        report = w.CreateReport(false, identity, instant);
        Check(report.Sketch == null && report.Status.Contains("Недейств") && !HtmlReport.Render(report).Contains("198,84955"),
            "Stale number in diagnostic HTML");
        w.NewDocument();
        w.SelectForm("GEO-T01");
        w.Dimensions[0].Text = "10000";
        w.SectionFields[0].Text = "0,1";
        var thin = w.CreateReport(false, identity, instant).Sketch!;
        Check(thin.Segments.All(s => s.StartX >= thin.MinX && s.StartX <= thin.MaxX &&
            s.StartY >= thin.MinY && s.StartY <= thin.MaxY &&
            s.EndX >= thin.MinX && s.EndX <= thin.MaxX && s.EndY >= thin.MinY && s.EndY <= thin.MaxY &&
            (s.StartX != s.EndX || s.StartY != s.EndY || s.RadiusMm != null)), "Dimension outside drawn bounds or degenerate line");
        w.NewDocument();
        foreach (var form in w.Catalog)
        {
            w.SelectForm(form.Id);
            w.Mirror = true; w.Reverse = true;
            var item = w.CreateReport(false, identity, instant);
            Check(item.Sketch != null && HtmlReport.Render(item).Contains("<svg"), "No sketch for " + form.Id);
            Check(PdfReport.Render(item).Length > 5000, "Missing PDF data for " + form.Id);
        }
    }
}
