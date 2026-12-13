using System.Text.Json.Nodes;
using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;

internal static partial class Program
{
    static void OutputChecks()
    {
        var w = new Workspace();
        var custom = new OutputFormat(OutputLengthUnit.Centimeter, OutputAngleUnit.Radian, OutputMassUnit.Gram,
            3, OutputSeparator.Point);
        var inches = custom with { LengthUnit = OutputLengthUnit.Inch, DecimalPlaces = 5, Separator = OutputSeparator.Comma };
        Check(w.DisplayUnits == OutputFormat.Default && !w.IsDirty, "Implicit custom settings");
        var preview = new OutputPreferences(w.DisplayUnits);
        preview.Digits = 3; preview.Length = "Centimeter"; preview.Angle = "Radian"; preview.Mass = "Gram";
        preview.Separator = "Point";
        Check(preview.Value == custom && preview.Preview.Contains("см") && preview.Preview.Contains("рад") &&
            preview.Preview.Contains(" г") && w.DisplayUnits == OutputFormat.Default, "Preview changed project before approval");
        preview.Reset(); Check(preview.Value == OutputFormat.Default, "Cannot restore standard settings");
        w.Blank.MaterialKey = "aurubis.cu-etp";
        w.Spatial.Example();
        w.BeginBatch();
        w.Batch.Selected!.Designation = "Контроль";
        w.Batch.Selected.Checked = true;
        w.ActiveMethod = CalculationMethods.Springback; w.LoadExample();
        var drawing = w.Drawing.Model; var mass = w.Blank.Result; var tube = w.Spatial.Geometry;
        var batch = w.Batch.Selected.Blank;
        var parts = w.Dimensions.Select(x => x.Text).ToArray();
        var method = w.Evaluation.Values.Select(x => x.Exact).ToArray();
        var tubeRaw = w.Spatial.Equation;
        var proposed = w.PrepareBatchTransfer(); proposed.Confirmed = true; proposed.Apply();
        var demand = w.Cutting.Demands.Single();
        var root = Directory.CreateTempSubdirectory("bc-output-");
        try
        {
            var before = Path.Combine(root.FullName, "до.csv");
            var after = Path.Combine(root.FullName, "после.csv");
            var path = Path.Combine(root.FullName, "Единицы.bcproj");
            w.Batch.WriteCsv(before);
            w.SaveAs(path);
            Check(!w.IsDirty, "Save did not clear dirty state");
            w.ChooseOutput(custom);
            Check(w.IsDirty && w.Drawing.Length == "19.885 см" && w.Drawing.Exact.EndsWith(" мм") &&
                w.Drawing.Terms.First(t => t.Id == "A1").Detail.Contains("рад") && w.Drawing.Summary.Contains("19.885 см"),
                "Caption displays a unit inconsistent with its value");
            Check(w.Blank.Length == "19.885 см" && w.Blank.Area == "0.283 см²" &&
                w.Blank.BlankMass == custom.Mass(mass!.BlankMassKg!.Value).Display && w.Blank.RawLength.EndsWith(" мм"),
                "Length, area or mass unit incorrect");
            Check(w.Batch.Selected!.Length == "19.885 см" && w.Batch.Selected.Mass == w.Blank.BlankMass &&
                w.Batch.Selected.ResultSummary.Contains("19.885 см") && w.Batch.Selected.Drawing.Length == "19.885 см",
                "Batch row failed to follow display preference");
            Check(w.Evaluation.Values[0].Value == "1.358 рад" && w.Evaluation.Values.Select(x => x.Exact).SequenceEqual(method),
                "Angle output changed internal results");
            Check(w.Spatial.Axis == "6.642 см" && w.Spatial.Equation == tubeRaw,
                "Spatial units changed construction");
            Check(ReferenceEquals(drawing, w.Drawing.Model) && ReferenceEquals(mass, w.Blank.Result) &&
                ReferenceEquals(tube, w.Spatial.Geometry) && ReferenceEquals(batch, w.Batch.Selected.Blank) &&
                ReferenceEquals(demand, w.Cutting.Demands.Single()) && !demand.IsStale &&
                parts.SequenceEqual(w.Dimensions.Select(x => x.Text)), "Formatting reran the engine or changed source data");
            w.Batch.WriteCsv(after);
            Check(File.ReadAllBytes(before).SequenceEqual(File.ReadAllBytes(after)), "Display settings changed exact export");
            var single = w.CreateReport(false, w.ReportIdentityFor(false), DateTimeOffset.UnixEpoch);
            var group = w.CreateReport(true, w.ReportIdentityFor(true), DateTimeOffset.UnixEpoch);
            var angles = w.CreateMethodReport(w.MethodIdentity, DateTimeOffset.UnixEpoch);
            var spatial = w.Spatial.Sheet().Snapshot;
            foreach (var sheet in new[] { single, group })
                Check(sheet.Results.Any(r => r.Value == "19.885 см") && sheet.Results.Any(r => r.Value.StartsWith("198,849555")) &&
                      sheet.Mass.Any(r => r.Value == w.Blank.BlankMass) &&
                      sheet.Diagnostics.Any(r => r.Value.Contains("производственн")), "Report mixed exact and display values");
            Check(angles.Results.Any(r => r.Value == "1.358 рад") && angles.Results.Any(r => r.Value == method[0]) &&
                spatial.Results.Any(r => r.Value == "6.642 см"), "Independent reports lost rounded results");
            if (Environment.GetEnvironmentVariable("BENDCALC_REPORT_ARTIFACTS") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                PdfReport.WriteNew(Path.Combine(dir, "units.pdf"), single);
                HtmlReport.WriteNew(Path.Combine(dir, "units.html"), HtmlReport.Render(single));
            }
            w.Undo();
            Check(!w.IsDirty && w.DisplayUnits == OutputFormat.Default && ReferenceEquals(drawing,w.Drawing.Model),
                "Undoing units changed calculation or revision");
            w.Redo(); Check(w.DisplayUnits == custom && w.Drawing.Length == "19.885 см", "Redo did not restore display");
            w.Save();
            var archive = JsonNode.Parse(File.ReadAllBytes(path))!["data"]!;
            Check(archive["archive"]!["display"]!["axis"]!["roundedText"]!.GetValue<string>() == "19.885" &&
                archive["archive"]!["geometry"]!["lengthMm"]!.GetValue<double>() == drawing!.Length,
                "Project did not separate raw and rounded readings");
            var reopened = new Workspace(); reopened.Open(path);
            Check(reopened.DisplayUnits == custom && reopened.Drawing.Length == "19.885 см" &&
                !reopened.Cutting.HasStaleSources && !reopened.IsDirty, "Format or dependencies changed across save");
            reopened.ChooseOutput(inches);
            Check(reopened.Drawing.Length == "7,82872 дюйм" && w.Drawing.Length == "19.885 см" &&
                single.Results.Any(r => r.Value == "19.885 см"), "Format leaked to another workspace or previous report");
            reopened.ChooseOutput(custom with { DecimalPlaces = 0 });
            Check(reopened.Drawing.Length == "20 см" && reopened.Blank.Area.Contains("> 0"),
                "Small positive area presented as exact zero");
            try { reopened.ChooseOutput(custom with { DecimalPlaces = 11 }); Check(false, "Invalid precision applied"); }
            catch (ArgumentException) { Check(reopened.DisplayUnits.DecimalPlaces == 0, "Rejected format partially applied"); }
            archive["draft"]!["presentation"]!["lengthUnit"] = 99;
            var invalid = Path.Combine(root.FullName, "Повреждённый формат.bcproj");
            File.WriteAllText(invalid, archive.Root.ToJsonString());
            try { reopened.Open(invalid); Check(false, "Unknown output unit accepted"); }
            catch (FormatException) { Check(reopened.DisplayUnits.DecimalPlaces == 0, "Bad format destroyed current document"); }
            reopened.NewDocument();
            Check(reopened.DisplayUnits == OutputFormat.Default, "Output format retained by new project");
        }
        finally { root.Delete(true); }
        w.ActiveMethod = w.Methods.Single(m => m.Id == "sheet.hole.flat.zone");
        w.LoadExample(); w.MethodFields.First(f => f.Key == "center").Text = "4,999999";
        Check(w.Evaluation.Values[0].Value.Contains("< 0") && w.Evaluation.Values[0].Exact == "-0,000001 мм" &&
            w.Evaluation.Diagnostics.Any(n => n.Code == "BC-008"), "Rounding hid a negative gap");
        w.Dimensions[0].Text = "1,"; w.ChooseOutput(OutputFormat.Default);
        Check(w.Drawing.Model == null && w.Drawing.Length == "—" && w.Blank.Length == "—" &&
            w.Dimensions[0].Text == "1,", "Formatting revived invalid geometry");
    }
}
