using System.Text;
using BendCalc.Desktop.Presentation;
using BendCalc.Dxf;
using BendCalc.Infrastructure.Export;

internal static partial class Program
{
    static void DxfChecks()
    {
        var dir = Directory.CreateTempSubdirectory("BendCalc-Dxf-");
        try
        {
            string At(string name) => Path.Combine(dir.FullName, name);
            static string Exchange(string entities, int code = 4) =>
                $"0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n{code}\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n{entities}0\nENDSEC\n0\nEOF\n";
            string path = At("скоба.dxf");
            var w = new Workspace();
            var expected = w.Drawing.Model!;
            w.ExportDxf(path, true, true);
            var bytes = File.ReadAllBytes(path);
            var doc = DxfExchange.Inspect(bytes);
            Check(doc.IsReadable && doc.ModelIds("AXIS").Count == 5 && doc.ModelIds("AUX").Count == 4 &&
                doc.ModelIds("CONTOUR").Count == 12, "Missing DXF layers or geometry.");
            Check(doc.Entities.Count(e => e.Layer == "AXIS" && e.Kind == "ARC") == 2, "Arcs lost to tessellation");
            try { w.ExportDxf(path, false, false); Check(false, "Existing DXF replaced"); }
            catch (IOException) { Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "Original DXF damaged"); }
            var ui = w.CreateDxf();
            ui.Open(path);
            Check(ui.ModelRows.Count == doc.Entities.Count && ui.SelectedCount == 0 && !ui.CanConfirm,
                "Automatic selection of drawing");
            Check(!ui.CanChooseUnit && ui.UnitKey == "Millimeters", "Known units not locked");
            ui.UnitKey = "Feet";
            Check(ui.UnitKey == "Millimeters", "Units changed without consent");
            ui.AddLayer("AXIS");
            Check(ui.SelectedCount == 5 && !ui.Preview() && !ui.CanConfirm, "Automatic assumption of path role");
            ui.PathKey = "Axis";
            Check(!w.ApplyDxf(ui), "Imported without first previewing");
            Check(ui.Preview() && ui.TraceRows.Count == 5 && ui.CanConfirm && !w.IsDirty, "No trace before confirmation");
            Near(6, ui.TraceRows[1].Source.RadiusMm);
            ui.Reverse = true;
            Check(!ui.CanConfirm && ui.TraceRows.Count == 0 && !w.ApplyDxf(ui), "Confirmed an obsolete trace");
            Check(ui.Preview(), "Reversed preview failed");
            Near(expected.Segments[^1].End.X, ui.TraceRows[0].Source.StartMm.X);
            Check(w.ApplyDxf(ui) && w.IsChain && w.HasDxf && !ui.CanConfirm && w.DxfVerification == DxfVerification.Matched,
                "No editable chain after approved import");
            Near(expected.Length, w.Drawing.Model?.Length);
            Check(w.Links[1].Label.Contains(':'), "No trace ID on links");
            Check(!w.ApplyDxf(ui), "Could reuse an earlier confirmation");
            w.Undo();
            Check(!w.HasDxf && !w.IsDirty && w.IsTemplate, "DXF import not a single undoable change");
            w.Redo();
            Check(w.HasDxf && w.DxfSummary.Contains("скоба.dxf"), "Source not attached");
            w.Links[0].Size.Text = "48";
            Check(w.DxfSummary.Contains("изменена"), "Edited copy presented as original");
            Near(expected.Length - 2, w.Drawing.Model?.Length);
            w.SaveAs(At("чертёж.bcproj"));
            var copy = new Workspace();
            copy.Open(At("чертёж.bcproj"));
            Check(copy.HasDxf && copy.DxfVerification == DxfVerification.Unchecked,
                "Untrusted project silently opened an external file");
            Check(copy.VerifyDxf(path) == DxfVerification.Matched, "Valid hash rejected");
            File.WriteAllText(path, "invalid");
            Check(copy.VerifyDxf(path) == DxfVerification.Changed && !copy.IsDirty, "Replaced DXF not detected");
            File.Delete(path);
            Check(copy.VerifyDxf(path) == DxfVerification.Missing, "Removed DXF not detected");
            Near(expected.Length - 2, copy.Drawing.Model?.Length);
            var report = copy.CreateReport(false, copy.ReportIdentityFor(false), DateTimeOffset.UnixEpoch);
            Check(report.Inputs.Any(i => i.Value.Contains(doc.SourceSha256)) &&
                !HtmlReport.Render(report).Contains(dir.FullName), "Missing DXF digest or leaked local path");
            const string line = "0\nLINE\n8\nPATH\n10\n0\n20\n1\n30\n2\n11\n10\n21\n1\n31\n2\n";
            const string unsupported = "0\nSPLINE\n8\nPATH\n";
            const string paper = "0\nLINE\n8\nPATH\n67\n1\n10\n0\n20\n1\n11\n25\n21\n1\n";
            File.WriteAllText(path, Exchange(line + unsupported + paper, 0), Encoding.ASCII);
            ui = w.CreateDxf();
            ui.Open(path);
            Check(ui.ModelRows.Count == 2 && ui.PaperRows.Count == 1 && ui.CanChooseUnit && ui.UnitKey == "",
                "Paper space or unknown units not distinguished");
            ui.AddLayer("PATH");
            ui.PathKey = "LeftBoundary";
            Check(ui.SelectedCount == 2 && !ui.Preview() && ui.Notices.Any(n => n.Code == "BC-014"),
                "A layer lost an unsupported object, or unknown scale accepted");
            ui.UnitKey = "Centimeters";
            Check(!ui.Preview() && ui.Notices.Any(n => n.Code == "BC-015"), "Silently omitted unsupported entity");
            var omitted = ui.ModelRows.Single(x => !x.Entity.Supported);
            omitted.Omitted = true;
            Check(ui.Preview() && ui.OmittedCount == 1 && ui.PreviewText.Contains("20"), "No plane or omission preview");
            omitted.Omitted = false;
            Check(!ui.CanConfirm && !w.ApplyDxf(ui), "Changed omissions reused confirmation");
            omitted.Omitted = true;
            Check(ui.Preview() && w.ApplyDxf(ui), "Explicit partial import denied");
            Check(w.Drawing.IsPartial && w.Blank.Result?.BlankLengthMm == null && !w.Blank.CanTransfer &&
                !w.SendBlankToCutting() && !w.CanExportDxf, "Partial DXF leaked into full output");
            Near(100, w.Drawing.Model?.Length);
            Near(7, w.Drawing.Model?.Segments[0].Start.Y);
            try { w.ExportDxf(At("частичный.dxf"), false, false); Check(false, "Partial exported"); }
            catch (InvalidOperationException) { Check(!File.Exists(At("частичный.dxf")), "Partial created file"); }
            w.Links[0].Size.Text = "111";
            w.SaveAs(At("частичный.bcproj"));
            copy.Open(At("частичный.bcproj"));
            Check(copy.Drawing.IsPartial && !copy.Blank.CanTransfer && copy.DxfSummary.Contains("исключено: 1"),
                "Partial lost after editing or reopening");
            Near(111, copy.Drawing.Model?.Length);
            var partialReport = copy.CreateReport(false, copy.ReportIdentityFor(false), DateTimeOffset.UnixEpoch);
            Check(partialReport.Status.Contains("Частичн") && HtmlReport.Render(partialReport).Contains(omitted.Entity.Id),
                "Exclusion not reported");
            Check(!copy.Drawing.AccessibleSummary.Contains("Полная") && !partialReport.Results.Any(r => r.Name.Contains("Полная")) &&
                !partialReport.Breakdown.Any(r => r.Name.Contains("полной")), "Partial reported as full measurement");
            File.WriteAllText(path, Exchange(line, 3), Encoding.ASCII);
            ui = w.CreateDxf();
            ui.Open(path);
            ui.AddLayer("PATH");
            ui.PathKey = "Axis";
            ui.UnitKey = "Meters";
            Check(!ui.CanChooseUnit && !ui.Preview() && ui.Notices.Any(n => n.Code == "BC-014"),
                "Substituted an unsupported known scale");
            const string ring = "0\nCIRCLE\n8\nPATH\n10\n3\n20\n4\n40\n12\n";
            File.WriteAllText(path, Exchange(ring), Encoding.ASCII);
            ui.Open(path);
            ui.AddLayer("PATH");
            ui.PathKey = "RightBoundary";
            Check(ui.Preview() && w.ApplyDxf(ui) && w.Drawing.Model?.Closed == true && !w.Drawing.IsPartial,
                "Closed contour did not become an editable ring");
            Near(9 * Math.Tau, w.Drawing.Model!.Length);
            ui = w.CreateDxf();
            ui.Open(path);
            ui.AddLayer("PATH"); ui.PathKey = "Axis";
            Check(ui.Preview(), "Ring preview");
            File.WriteAllText(path, Exchange(line), Encoding.ASCII);
            Check(!w.ApplyDxf(ui) && !ui.CanConfirm && !ui.Preview(), "Source swapped between preview and confirmation");
            Near(9 * Math.Tau, w.Drawing.Model?.Length);
            ui.Open(path);
            ui.AddLayer("PATH"); ui.PathKey = "Axis";
            Check(ui.Preview(), "No preselection");
            ui.ClearSelection();
            Check(!ui.CanConfirm && ui.TraceRows.Count == 0 && ui.SelectedCount == 0 && !ui.Preview(),
                "Cleared selection retained a preview");
            ui.ModelRows[0].Add();
            Check(ui.Preview(), "Independent selection unavailable");
            w.SectionFields[0].Text = "5";
            Check(!w.ApplyDxf(ui) && ui.Notices.Any(n => n.Code == "BC-013"), "Stale section accepted");
            var restricted = new Workspace();
            restricted.SectionName = "Rectangle";
            ui = restricted.CreateDxf();
            ui.Open(path); ui.AddLayer("PATH"); ui.PathKey = "Axis";
            Check(!ui.HasSection && !ui.Preview(), "Missing orientation accepted");
            foreach (var f in restricted.SectionFields)
                f.Text = f.Key switch { "size" => "8", "height" => "4", _ => "90" };
            ui = restricted.CreateDxf();
            ui.Open(path); ui.AddLayer("PATH"); ui.PathKey = "LeftBoundary";
            Check(ui.Preview() && restricted.ApplyDxf(ui), "Oriented section not accepted");
            Near(-1, restricted.Drawing.Model?.Segments[0].Start.Y);
            File.WriteAllText(path, Exchange(line) + "0\nEXTRA\n", Encoding.ASCII);
            ui = restricted.CreateDxf();
            ui.Open(path);
            Check(!ui.Preview() && ui.Notices.Count > 0 && !ui.CanConfirm, "Malformed file importable");
            using (var file = File.Create(path)) file.SetLength(DxfExchange.MaxBytes + 1);
            try { ui.Open(path); Check(false, "Oversize file accepted"); }
            catch (InvalidDataException) { Check(ui.ModelRows.Count == 0, "Previous file retained after read failure"); }
        }
        finally { dir.Delete(true); }
    }
}
