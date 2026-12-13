using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;
using BendCalc.Spatial;

internal static partial class Program
{
    static void SpatialChecks()
    {
        var w = new Workspace();
        var t = w.Spatial;
        var identity = new ReportIdentity("ТБ-14", "Труба", "02", "", "");
        var original = w.Drawing.Model!.Length;
        var expected = 35 + 10 * Math.PI;
        void Set(string key, string value) => t.Fields.Single(f => f.Key == key).Text = value;
        Check(!t.Valid && !w.IsDirty && !t.IsExample && t.Scene == null, "Implicit spatial output");
        t.Example();
        Check(t.IsExample && w.IsDirty && t.Valid && t.Map.Count == 5 && t.Scene?.Strokes.Count == 5,
            "Missing spatial demo path");
        Near(expected, t.Geometry?.TotalLengthMm);
        Near(expected, t.Stock?.BlankLengthMm);
        Near(30, t.Map[^1].Segment.End.X);
        Near(25, t.Map[^1].Segment.End.Y);
        Near(20, t.Map[^1].Segment.End.Z);
        Near(1, t.Map[3].Segment.PlaneNormal.X);
        Check(t.Scene!.Strokes[1].Points.Length > 3 && t.Map[3].Turn.Contains("90") && t.Map[3].Roll.Contains("90"),
            "Bends do not expose independent roll and turn");
        foreach (var part in t.Map)
        {
            var stroke = t.Scene.Strokes.Single(p => p.Id == part.Id);
            Near(part.Segment.Start.X, stroke.Points.First().X);
            Near(part.Segment.End.Y, stroke.Points.Last().Y);
            Near(part.Segment.End.Z, stroke.Points.Last().Z);
        }
        Set("x", "40"); Set("y", "-2"); Set("z", "12");
        Near(70, t.Map[^1].Segment.End.X);
        Near(23, t.Map[^1].Segment.End.Y);
        Near(32, t.Map[^1].Segment.End.Z);
        Near(expected, t.Geometry?.TotalLengthMm);
        Set("nx", "1");
        Check(!t.Valid && t.Map.Count == 0 && t.Scene == null && t.Stock == null &&
            t.Notices.Any(x => x.Code == "BC-006"), "Invalid frame retained prior answers");
        w.Undo(); Near(expected, t.Geometry?.TotalLengthMm);
        Set("wall", "3");
        Check(!t.Valid && t.Notices.Any(x => x.Code == "BC-002"), "Tube with zero bore accepted");
        w.Undo();
        t.Rows[1].Turn = "190";
        Check(!t.Valid && t.Map.Count == 0, "Improper bend turn accepted");
        t.Rows[1].Turn = "90";
        t.Rows[3].Roll = "90,";
        Check(!t.Valid && t.Scene == null, "Invalid roll retained sketch");
        w.Undo();
        t.UseEnds = true;
        Check(t.Valid && t.Stock?.BlankLengthMm == null && t.Geometry?.TotalLengthMm != null, "Missing trims converted to zeros");
        Set("first", "3,5"); Set("last", "2"); Set("basis", "Чертёж"); Set("operation", "Подрезка");
        Near(expected + 5.5, t.Stock?.BlankLengthMm);
        t.MassKey = "density";
        Set("density", "7850"); Set("name", "Материал"); Set("state", "Поставка");
        Set("source", "Протокол партии"); Set("version", "1"); Set("mid", "m1");
        Check(t.NeedConfirmation && t.Stock?.ProductMassKg == null, "Density activated without consent");
        t.ConfirmMaterial();
        Near(expected * (Math.PI * 5) * 7850e-9, t.Stock?.ProductMassKg);
        Near((expected + 5.5) * (Math.PI * 5) * 7850e-9, t.Stock?.BlankMassKg);
        Set("wall", "0,8");
        Check(t.NeedConfirmation && t.Stock?.ProductMassKg == null && t.Valid, "Mass stuck after section change");
        t.Shape = "profile";
        Set("profile", "P.06"); Set("width", "6"); Set("height", "4");
        Check(!t.Valid && t.Notices.Any(n => n.Target.Contains("Ориентация")), "Unknown profile orientation silently assumed");
        Set("orientation", "30");
        Check(t.Valid && t.OrientationText.Contains("30"), "Profile orientation not preserved");
        t.ConfirmMaterial();
        Check(t.Stock?.ProductMassKg == null && t.Stock?.SectionAreaMm2 == null,
            "Inferred hollow section area from rectangular envelope");
        Set("area", "25"); Set("areaSource", "Чертёж профиля"); Set("areaVersion", "03");
        t.ConfirmMaterial();
        Check(t.Stock?.ProductMassKg == null && t.Valid, "Area exceeding envelope accepted");
        Set("area", "8,1");
        t.ConfirmMaterial();
        Near(expected * 8.1 * 7850e-9, t.Stock?.ProductMassKg);
        t.MassKey = "linear";
        Set("linear", "0,45");
        t.ConfirmMaterial();
        Near(expected * .45e-3, t.Stock?.ProductMassKg);
        Check(t.Stock?.MassBasis == MassBasis.LinearWeight && t.Stock.SectionAreaMm2 == null,
            "Mixed density and weight bases");
        t.Remember(identity);
        var report = t.Sheet().Snapshot;
        Check(report.Identity == identity && report.Sketch?.ProjectionNote != null &&
            report.Inputs.Any(i => i.Value.Contains("P.06")) && report.Breakdown.Any(v => v.Value.Contains("70")) &&
            report.Diagnostics.Any(x => x.Value.Contains("не управляющая", StringComparison.OrdinalIgnoreCase)),
            "Missing spatial report data or CNC disclaimer");
        Check(HtmlReport.Render(report).Contains("Подрезка") && PdfReport.Render(report).AsSpan().StartsWith("%PDF-"u8),
            "Spatial report not printable");
        if (Environment.GetEnvironmentVariable("BENDCALC_REPORT_ARTIFACTS") is { Length: > 0 } output)
            PdfReport.WriteNew(Path.Combine(output, "tube.pdf"), report);
        var dir = Directory.CreateTempSubdirectory("BendCalc-Spatial-");
        try
        {
            string At(string filename) => Path.Combine(dir.FullName, filename);
            t.ExportMap(At("карта.csv"), false);
            string csv = File.ReadAllText(At("карта.csv"));
            Check(csv.Contains("не управляющая") && csv.Contains("P.06") && csv.Contains("70") && csv.Contains("90"),
                "Map export has no profile, coordinates, roll or disclosure");
            t.ExportMap(At("карта.xlsx"), true);
            var book = XlsxExchange.Read(At("карта.xlsx"), "Карта гибки");
            Check(book.Rows.Count == 6 && book.Rows[1].Cells.Any(c => c.Kind == XlsxCellKind.Number), "Map XLSX lot");
            w.SaveAs(At("труба.bcproj"));
            var copy = new Workspace();
            copy.Open(At("труба.bcproj"));
            Near(expected * .45e-3, copy.Spatial.Stock?.ProductMassKg);
            Check(copy.Spatial.IsExample && !copy.Spatial.NeedConfirmation && copy.Spatial.Sheet().Snapshot.Identity == identity,
                "Spatial identity lost");
            Set("last", "2,");
            w.Save();
            copy.Open(At("труба.bcproj"));
            Check(copy.Spatial.Valid && copy.Spatial.Stock?.BlankLengthMm == null && copy.Spatial.Map.Count == 5,
                "Invalid allowance blocked independent geometry");
            Near(expected * .45e-3, copy.Spatial.Stock?.ProductMassKg);
            t.Clear();
            Check(!t.Valid && !t.IsExample && t.Rows.Count == 0 && t.MassKey == "none", "Clearing kept prior assumptions");
            try { t.ExportMap(At("invalid.csv"), false); Check(false, "Exported invalid map"); }
            catch (InvalidOperationException) { Check(!File.Exists(At("invalid.csv")), "Invalid map created"); }
        }
        finally { dir.Delete(true); }
        Set("diameter", "6"); Set("wall", "1");
        t.Add(false); t.Rows[0].Size = "60";
        t.Add(true); t.Rows[1].Size = "10"; t.Rows[1].Turn = "180"; t.Rows[1].Roll = "0";
        t.Duplicate(t.Rows[1]);
        Check(t.Rows[2].Id != t.Rows[1].Id && t.Rows[2].Turn == "180", "Link not independently duplicated");
        t.Rows[2].Size = "11";
        Check(t.Geometry is { IsValid: true, Clearance: SpatialClearance.Indeterminate } &&
            t.Status.Contains("не подтверждён") && t.Geometry.TotalLengthMm > 0 && t.Sheet().Snapshot.Status.Contains("не подтверждён"),
            "Conservative clearance warning misreported");
        var first = t.Rows[0].Id;
        t.Move(t.Rows[0], 1);
        Check(t.Rows[1].Id == first, "Order not changed");
        t.Remove(t.Rows[0]);
        Check(t.Rows.Count == 2 && t.Rows[0].Id == first, "Delete failed");
        w.Undo(); Check(t.Rows.Count == 3, "Undo did not restore removed segment");
        Near(original, w.Drawing.Model?.Length);
    }
}
