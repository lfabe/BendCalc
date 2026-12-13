using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;

internal static partial class Program
{
    static void BlankChecks()
    {
        var w = new Workspace();
        var b = w.Blank;
        Check(b.Result?.Status == CalculationStatus.Geometric && b.Result.TechnicalCorrectionMm == null &&
            b.Result.BlankMassKg == null, "Implicit density or correction");
        b.AddAllowance();
        Check(!b.CanTransfer && b.Result?.BlankLengthMm == null, "Unnamed addition allowed");
        void Fill(AllowanceRow row, string id)
        {
            row.Id = id; row.Purpose = "Торец"; row.Basis = "Карта 1"; row.Operation = "Обрезка";
            row.Length = "+1,5";
        }
        Fill(b.Allowances[0], "end1");
        b.AddAllowance(); Fill(b.Allowances[1], "end2");
        Near(198.849555921539, b.Result?.GeometricLengthMm);
        Near(201.849555921539, b.Result?.BlankLengthMm);
        Near(3, b.Result?.AllowanceTotalMm);
        b.Allowances[1].Id = "end1";
        Check(!b.CanTransfer && b.Result?.BlankLengthMm == null, "Double-counted effect");
        b.Allowances[1].Id = "end2";
        b.MaterialKey = "am.mbq";
        Check(b.Result?.BlankMassKg == null && b.Result?.BlankLengthMm > 0,
            "MBQ outside diameter range must leave the length but suppress the mass");
        b.MaterialKey = "aurubis.cu-etp";
        Check(b.Result?.Density is { Kind: MaterialDataKind.Published, DensityKgPerM3: 8940 },
            "Published catalog not applied");
        b.CopyPublished();
        Field Material(string key) => b.MaterialFields.Single(x => x.Key == key);
        Material("value").Text = "7800";
        Material("id").Text = "MAT-QA";
        Material("source").Text = "Измерение 01";
        Check(b.Result?.Density is { Kind: MaterialDataKind.User } && DensityCatalog.All[0].DensityKgPerM3 == 7850,
            "Edited density still published or damaged the seed");
        Near(.043854242144499465, b.Result?.ProductMassKg);
        Near(.044515861557345476, b.Result?.BlankMassKg);
        Material("value").Text = "";
        Check(b.Result?.BlankMassKg == null && b.Result?.BlankLengthMm > 0, "Mass error hid independent length");
        Material("value").Text = "7800";
        b.UseCorrection = true;
        Field Correction(string key) => b.CorrectionFields.Single(x => x.Key == key);
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["delta"] = "-0,5", ["basis"] = "Замер", ["operation"] = "Гибка",
            ["code"] = "beta", ["version"] = "1", ["source"] = "Карта 3",
            ["author"] = "QA", ["date"] = "13.12.2026"
        }) Correction(key).Text = value;
        b.ConfirmCorrection();
        Near(201.349555921539, b.Result?.BlankLengthMm);
        Check(b.Result?.Status == CalculationStatus.Profiled, "User correction not labelled");
        w.Dimensions[0].Text = "55";
        Check(!b.CanTransfer && b.Notices.Any(x => x.Code == "BC-012"), "Correction silently applied to another bend");
        w.Undo();
        Near(201.349555921539, b.Result?.BlankLengthMm);
        Check(w.SendBlankToCutting(), "Unable to import a valid blank");
        var row = w.Cutting.Demands.Single();
        Near(201.349555921539, Numbers.Parse(row.Length));
        Check(row.Confirmed && row.Source.Contains("blank.additive"), "No trace back to the blank");
        row.Length = "203,5";
        Check(!row.Confirmed && !row.Source.Contains("blank.additive"), "Edited length kept an obsolete source");
        var dir = Directory.CreateTempSubdirectory("BendCalc-Mass-");
        try
        {
            var p = Path.Combine(dir.FullName, "проба.bcproj");
            w.SaveAs(p);
            var clone = new Workspace();
            clone.Open(p);
            Near(201.349555921539, clone.Blank.Result?.BlankLengthMm);
            Check(clone.Blank.Result?.Density is { Id: "MAT-QA", Kind: MaterialDataKind.User }
                && clone.Blank.Allowances.Count == 2, "Lost material or allowances");
        }
        finally { dir.Delete(recursive: true); }
        b.UseCorrection = false;
        b.MaterialKey = "linear";
        Check(Material("value").Text == "", "Reinterpreted density as kg/m");
        Material("value").Text = "0,22053980428200347";
        b.ConfirmLinearSection();
        Near(.044515861557345476, b.Result?.BlankMassKg);
        w.SectionFields[0].Text = "7";
        Check(b.Result?.BlankMassKg == null && b.Result?.BlankLengthMm > 0, "Linear weight applied to changed section");
        w.SectionFields[0].Text = "6";
        w.EditAsChain();
        w.Links[0].Included = false;
        Check(b.Result?.Status == CalculationStatus.Partial && !w.SendBlankToCutting() &&
            w.Cutting.Demands.Count == 1, "Partial length went to cutting");
        w.NewDocument();
        b.IsTube = true;
        b.Wall = "1";
        Near(15.707963267948966, b.Result?.SectionAreaMm2);
        b.Wall = "3";
        Check(!b.CanTransfer, "Tube with no internal opening");
        w.NewDocument();
        w.Dimensions[0].Text = "1,";
        Check(b.Result == null && !b.CanTransfer, "Invalid geometry retained blank or mass");
    }
}
