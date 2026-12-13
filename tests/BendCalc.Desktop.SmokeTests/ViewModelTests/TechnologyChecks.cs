using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;

internal static partial class Program
{
    static void TechnologyChecks()
    {
        var w = new Workspace();
        string[] methods = ["sheet.air.v90", "sheet.radius.ssab.700mcd-e", "sheet.radius.profile",
            "sheet.hole.outside.90", "sheet.hole.flat.zone"];
        Field F(string key) => w.MethodFields.Single(x => x.Key == key);
        void Change(string key, string value) => F(key).Text = value;
        void Select(string id)
        {
            Check(w.Methods.Any(m => m.Id == id), "Method not reachable: " + id);
            w.ActiveMethod = w.Methods.Single(m => m.Id == id);
            w.LoadExample();
        }
        CalculationReport Report() => w.CreateMethodReport(w.MethodIdentity, DateTimeOffset.UnixEpoch);
        bool Has(string code) => w.Evaluation.Diagnostics.Any(x => x.Code == code);
        void Blocked(string code) => Check(!w.Evaluation.Values.Any() && Has(code) &&
            Report().Status.Contains("Недействительный") && Report().Results.Single().Name == "Результат",
            "Unsupported input returned output " + w.ActiveMethod.Id + " / " + code);
        void Values(params string[] expected) => Check(w.Evaluation.Values.Select(x => x.Exact).SequenceEqual(expected),
            "Wrong values " + w.ActiveMethod.Id + ": " + string.Join("; ", w.Evaluation.Values.Select(x => x.Exact)));

        foreach (var id in methods)
        {
            Select(id);
            Check(w.Evaluation.IsExample && w.Evaluation.Substitution != "" &&
                Report().Breakdown.Any(i => i.Name == "Подстановка" && i.Value == w.Evaluation.Substitution),
                "Missing substitution " + id);
            Check(Report().Method.Source != "" && Report().Method.Applicability != "" && Report().Sketch == null,
                "Missing applicability " + id);
            string html = HtmlReport.Render(Report());
            Check(html.Contains("Результаты расчёта") && html.Contains("Для этой методики эскиз не предусмотрен."),
                "Wrong heading or sketch status in standalone report " + id);
            if (Environment.GetEnvironmentVariable("BENDCALC_REPORT_ARTIFACTS") is { Length: > 0 } destination)
            {
                Directory.CreateDirectory(destination);
                PdfReport.WriteNew(Path.Combine(destination, id + ".pdf"), Report());
                HtmlReport.WriteNew(Path.Combine(destination, id + ".html"), HtmlReport.Render(Report()));
            }
            var old = w.MethodFields.First();
            w.ClearMethod();
            Check(w.MethodFields.All(x => x.Text == "") && !w.Evaluation.IsExample, "Implicit data");
            old.Text = "20";
            Check(w.MethodFields.All(x => x.Text == ""), "Orphaned field changed live draft");
            Blocked("BC-001");
        }
        Select(methods[0]);
        Values("186,375 кН", "12,32 мм", "2,56 мм", "16 мм");
        Check(Report().Method.Source.Contains("bystronic.com") && Report().Method.Source.Contains("selmach.com") &&
            Report().Inputs.Any(i => i.Value.Contains("Воздушная")) && !Has("BC-012"), "Process and published sources missing");
        Change("available", "12,31"); Check(Has("BC-012"), "Short flange unreported");
        Change("basis", "Tangency");
        Check(w.Evaluation.Values.Count == 4 && w.Evaluation.Diagnostics.Any(d => d.Reason.Contains("не сравнивалась")),
            "Wrong base compared");
        Change("available", ""); Change("basis", "");
        Check(w.Evaluation.Values.Count == 4 && !Has("BC-012"), "Optional flange treated as zero");
        Change("process", "Bottoming"); Blocked("BC-012");
        Change("process", "AirV"); Change("family", "Other"); Blocked("BC-012");
        Change("family", "MildSteel"); Change("turn", "-90"); Change("v", "9,999999"); Blocked("BC-012");
        Change("v", "10"); Values("298,2 кН", "7,7 мм", "1,6 мм", "16 мм");
        Change("v", "1e1"); Blocked("BC-002");
        Change("v", "10,0000000000000000000000000000000001"); Blocked("BC-002");
        Change("v", "10,0000001"); Blocked("BC-002");

        Select(methods[1]);
        Values("4,8 мм", "4,8 мм");
        Check(!Has("BC-012") && Report().Method.Source.Contains("ssab.com"), "Bad SSAB reference");
        Change("ri", "4,799999");
        Check(Has("BC-012") && w.Evaluation.Status.Contains("меньше"), "Missed radius violation");
        Change("ri", "4.800001"); Change("turn", "-90"); Check(!Has("BC-012"), "Signed turn unsupported");
        Change("grade", "Strenx700McE");
        Check(F("delivery").Text == "" && !w.Evaluation.Values.Any(), "Old grade confirmation silently reused");
        Change("delivery", "No"); Blocked("BC-012");
        Change("delivery", "Yes"); Change("orientation", "Along");
        foreach (var (t, minimum) in new[] {("2","1,6"),("3","2,4"),("3,01","3,612"),("6","7,2"),("6,01","9,616"),("10","16")})
        {
            Change("t", t); Values(minimum + " мм", "4,800001 мм");
        }
        foreach (var t in new[] {"1,99","3,005","6,001","10,01"}) { Change("t", t); Blocked("BC-012"); }
        Change("t", "4"); Change("turn", "89,999999"); Blocked("BC-012");

        Select(methods[2]);
        Values("2,4 мм", "1,8 мм", "12 мм");
        Change("source", "Свой протокол 7");
        Check(Report().Method.Source.Contains("Свой протокол 7") && Report().Method.Source.Contains(F("record").Text),
            "Report lost user provenance");
        Change("rule.grade", "Другая"); Blocked("BC-012");
        Change("grade", "Другая"); Change("turn", "80"); Blocked("BC-012");
        Change("rule.turn", "80"); Values("2,4 мм", "1,8 мм", "12 мм");
        Change("t", "2.500001"); Blocked("BC-012");
        Change("t", "2,5"); Change("source", ""); Blocked("BC-001");

        Select(methods[3]);
        Values("8 мм", "8 мм");
        Check(!Has("BC-012") && Report().Method.Source.Contains("protolabs.com"), "Wrong hole boundary");
        Change("diameter", "5,000001"); Values("7,9999995 мм", "8 мм");
        Check(Has("BC-012") && w.Evaluation.Status.Contains("меньше"), "Lost submicron threshold");
        Change("turn", "45"); Blocked("BC-012");

        Select(methods[4]);
        w.ClearMethod();
        Change("center", "1,5"); Change("diameter", "2"); Change("ba", "1");
        Values("0 мм");
        Check(!w.Evaluation.IsExample && w.Evaluation.Status.Contains("Касание") && !Has("BC-008"), "Tangency is not overlap");
        Change("diameter", "2.000001"); Values("-0,0000005 мм");
        Check(Has("BC-008") && Report().Results.Single(i => i.Name == "Зазор до границы зоны").Value == "-0,0000005 мм" &&
            Report().Results.Single(i => i.Name == "Отображение · Зазор до границы зоны").Value.Contains("< 0"), "Negative gap rounded");
        Change("center", "0"); Values("-1,5000005 мм");
        w.Undo(); Values("-0,0000005 мм");
        var folder = Directory.CreateTempSubdirectory("bc-tech-");
        try
        {
            var path = Path.Combine(folder.FullName, "Оценки.bcproj");
            w.SaveAs(path);
            var reopened = new Workspace(); reopened.Open(path);
            Check(!reopened.IsDirty && reopened.ActiveMethod.Id == methods[4] &&
                reopened.MethodFields.Single(x => x.Key == "diameter").Text == "2.000001" &&
                reopened.Evaluation.Values.Single().Exact == "-0,0000005 мм" &&
                reopened.Evaluation.Diagnostics.Any(x => x.Code == "BC-008"), "Decimal draft lost on reopen");
            reopened.ActiveMethod = reopened.Methods.Single(m => m.Id == methods[1]);
            Check(!reopened.Evaluation.Values.Any() && reopened.MethodFields.Single(x => x.Key == "orientation").Text == "Along",
                "Invalid scope or option lost on reopen");
        }
        finally { folder.Delete(true); }
        foreach (var m in new[] { CalculationMethods.Ovality, CalculationMethods.Springback, CalculationMethods.TubeGeometry })
        {
            w.ActiveMethod = m; w.LoadExample();
            Check(w.Evaluation.Substitution != "" && Report().Breakdown.Any(i => i.Name == "Подстановка"),
                "Tube or springback substitution absent");
        }
    }
}
