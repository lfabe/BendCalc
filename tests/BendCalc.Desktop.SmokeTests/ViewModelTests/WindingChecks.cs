using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;

internal static partial class Program
{
    static void WindingChecks()
    {
        var w = new Workspace();
        var identity = new ReportIdentity("ВК-01", "Винт", "01", "Автор", "");
        var date = DateTimeOffset.UnixEpoch;
        Field Input(string name) => w.MethodFields.Single(f => f.Key == name);
        var source = w.Drawing.Model!.Length;
        Check(WindingCalculation.All.All(w.Methods.Contains), "Winding methods not reachable");
        foreach (var method in w.Methods)
        {
            w.ActiveMethod = method; w.LoadExample();
            Check(Help.Search(method.Id).Any(x => x.Title.Contains(method.Id)), "Help not indexed " + method.Id);
            var r = w.CreateMethodReport(identity, date);
            Check(r.Status.Contains("Демонстрац") && r.Method.Name.Contains(method.Id) &&
                r.Method.Version == method.Version && r.Results.Any(x => x.Value == w.Evaluation.Values[0].Exact),
                "Method report lacks provenance or values " + method.Id);
            Check(HtmlReport.Render(r).Contains(method.Id) && PdfReport.Render(r).AsSpan().StartsWith("%PDF-"u8),
                "Method report not exportable " + method.Id);
            if (!WindingCalculation.All.Contains(method))
            {
                Check(r.Sketch == null && w.Evaluation.Scene == null, "Method fell back to current geometric sketch");
                continue;
            }
            if (Environment.GetEnvironmentVariable("BENDCALC_REPORT_ARTIFACTS") is { Length: > 0 } output)
            {
                Directory.CreateDirectory(output);
                PdfReport.WriteNew(Path.Combine(output, method.Id + ".pdf"), r);
                HtmlReport.WriteNew(Path.Combine(output, method.Id + ".html"), HtmlReport.Render(r));
            }
            var winding = w.Evaluation.Winding!;
            Near(winding.TotalLengthMm, w.Evaluation.Values.First().Number);
            Check(r.Sketch != null && w.Evaluation.Scene?.Strokes.Single().Points.Length == winding.Waypoints.Length,
                "Missing core path " + method.Id);
            if (method == WindingCalculation.Ring)
            {
                Near(Math.Tau * 10, winding.TotalLengthMm);
                Check(winding.IsClosed && r.Sketch!.Segments.Single().RadiusMm == 10, "Ring treated as an open polygon");
            }
            if (method == WindingCalculation.CircularArc)
            {
                Near(Math.PI * 10, winding.TotalLengthMm);
                Check(!winding.IsClosed && r.Sketch!.Segments.Single().RadiusMm == 10, "Arc lost exact radius");
                Input("sweep").Text = "1";
                var minor = w.CreateMethodReport(identity, date).Sketch!;
                Check(minor.MaxX - minor.MinX < .01 && minor.MaxY - minor.MinY < .18,
                    "Small arc was shrunk into a full-circle viewport");
                Input("sweep").Text = "360";
                Check(w.Evaluation.Winding == null && w.Evaluation.Scene == null &&
                    w.Evaluation.Diagnostics.Any(d => d.Code == "BC-003"), "Automatic conversion of 360-degree arc");
            }
            if (method == WindingCalculation.Archimedean)
            {
                Check(Math.Abs(326.949963329309213476 - winding.TotalLengthMm) <= winding.EstimatedErrorMm &&
                    winding.EstimatedErrorMm <= 1e-6, "Quadrature error outside stated tolerance");
                Input("precision").Text = "1e-9";
                Near(326.949963329309213476, w.Evaluation.Winding?.TotalLengthMm);
                Check(winding.IntegrationPanels > 0 && w.Evaluation.Values.Any(o => o.Label.Contains("погрешност")),
                    "Missing integration accuracy");
                Input("panels").Text = "2,5";
                Check(w.Evaluation.Winding == null, "Fractional integration budget accepted");
                Input("panels").Text = "2";
                Input("precision").Text = "1e-18";
                Check(w.Evaluation.Winding == null && w.Evaluation.Diagnostics.Count > 0, "Unachievable accuracy accepted");
            }
            if (method == WindingCalculation.Helix)
            {
                Check(r.Inputs.Single(i => i.Name.StartsWith("n ·")).Value == "2,5 вит.",
                    "Dimensionless turns printed as a second number");
                Near(161.493841996292, winding.TotalLengthMm);
                Near(37.5, winding.RiseMm);
                Input("pitch").Text = "-15";
                Input("straight0").Text = "10";
                Input("straight1").Text = "15";
                Input("transition0").Text = "1,5";
                Input("transition1").Text = "2.5";
                Near(190.493841996292, w.Evaluation.Winding?.TotalLengthMm);
                Near(-37.5, w.Evaluation.Winding?.End.Z);
                w.LoadExample();
                Input("wire").Text = "7"; Input("pitch").Text = "6"; Input("turns").Text = "0,95";
                Near(-.497792933090388, w.Evaluation.Winding?.CenterlineMarginMm);
                Near(8.762580255367289, w.Evaluation.Winding?.CriticalDiskRadiusMm);
                Check(w.Evaluation.Values.Any(x => x.Label.Contains("не зазор")) &&
                    w.CreateMethodReport(identity, date).Method.Applicability.Contains("не является зазором"),
                    "Signed axis margin misrepresented");
                var scene = w.Evaluation.Scene!;
                var orthogonal = scene.Project(0, Math.PI / 2);
                var view = scene.Project(Math.PI / 3, Math.PI / 5);
                Check(orthogonal.Strokes.Count == 1 && !orthogonal.Strokes.Single().Points.SequenceEqual(view.Strokes.Single().Points)
                    && view.MaxX > view.MinX && view.MaxY > view.MinY, "Projection does not rotate or has empty extents");
                Input("turns").Text = "2,5";
                Check(w.Evaluation.Winding == null && w.Evaluation.Scene == null && w.Evaluation.Values.Count == 0,
                    "Failed normal-disk check retained a valid view");
                var invalid = w.CreateMethodReport(identity, date);
                Check(invalid.Sketch == null && invalid.Status.Contains("Недействител") &&
                    invalid.Diagnostics.Any(d => d.Name.Contains("BC-008")), "Failure report has stale values");
            }
            w.ClearMethod();
            Check(!w.Evaluation.IsExample && w.MethodFields.All(f => f.Text == ""), "Own input borrowed a demo number");
        }
        Near(source, w.Drawing.Model?.Length);
        w.ActiveMethod = WindingCalculation.Helix;
        w.LoadExample(); w.RememberMethodIdentity(identity);
        Input("turns").Text = "2,";
        Check(w.Evaluation.Winding == null, "Stale geometry during editing");
        w.Undo();
        Near(37.5, w.Evaluation.Winding?.RiseMm);
        w.Redo();
        var dir = Directory.CreateTempSubdirectory("BendCalc-Winding-");
        try
        {
            var path = Path.Combine(dir.FullName, "витки.bcproj");
            w.SaveAs(path);
            var copy = new Workspace();
            copy.Open(path);
            Check(copy.ActiveMethod == WindingCalculation.Helix && copy.Evaluation.Winding == null &&
                copy.MethodFields.Single(f => f.Key == "turns").Text == "2,", "Raw draft lost on save");
            Check(copy.MethodIdentity == identity && copy.ReportIdentityFor(false).Designation == "",
                "Method identity leaked to single part");
        }
        finally { dir.Delete(true); }
    }
}
