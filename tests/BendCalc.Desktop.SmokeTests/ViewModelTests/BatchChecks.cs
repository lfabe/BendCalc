using System.Diagnostics;
using BendCalc.Infrastructure.Export;
using BendCalc.Desktop.Presentation;

internal static partial class Program
{
    static void BatchChecks()
    {
        var w = new Workspace();
        var b = w.Batch;
        Check(w.BeginBatch(), "Current part did not seed a batch");
        var a = b.Rows.Single();
        Near(198.849555921539, a.Drawing.Model?.Length);
        Near(198.849555921539, a.Blank?.BlankLengthMm);
        a.Edit("H", "40"); a.Edit("B", "60");
        Near(158.849555921539, a.Drawing.Model?.Length);
        b.Duplicate();
        var c = b.Selected!;
        Check(a.Uid != c.Uid, "Duplicate has same identity");
        c.Edit("H", "45"); c.Edit("B", "70");
        Near(178.849555921539, c.Drawing.Model?.Length);
        b.Add();
        var d = b.Selected!;
        Near(198.849555921539, d.Drawing.Model?.Length);
        var frozen = b.Rows[0].Drawing;
        b.Common.Single(x => x.Key == "H").Text = "52";
        Check(ReferenceEquals(frozen, b.Rows[0].Drawing), "Common H re-evaluated an explicit row H");
        d.Edit("B", "H - 2 mm");
        Near(50, d.Resolved["B"]);
        Check(d.Origin("B").Contains("строка") && d.Origin("H").Contains("общее"), "No value provenance");
        foreach (var invalid in new[] { "H - 2", "H / 0", "H + unknown", "B", "H + 5 deg", "run()", "1," })
        {
            d.Edit("B", invalid);
            Check(!d.IsValid && d.Drawing.Model == null && d.Notices.Any(n => n.Code == "BC-009"),
                "Invalid expression passed: " + invalid);
            Near(158.849555921539, b.Rows[0].Drawing.Model?.Length);
        }
        d.Edit("H", "B"); d.Edit("B", "H");
        Check(!d.IsValid, "Indirect circular dependency accepted");
        d.Edit("H", ""); d.Edit("B", "5 cm");
        Near(50, d.Resolved["B"]);
        d.Edit("Rin", "0");
        Check(!d.IsValid && d.Blank == null, "Invalid radius left a blank in batch");
        d.Edit("Rin", "3");
        d.Quantity = "1,2";
        Check(!d.IsValid, "Invalid quantity accepted");
        d.Quantity = "2";
        d.Name = "=2+2";
        d.Note = "Проверка";
        var preview = b.PreviewText("B\tH\tИсполнение\r\n80\t50\t-03\r\n70\t45\t-04", true);
        Check(b.Rows.Count == 3 && preview.Valid, "Preview modified batch");
        preview.Map[1].Target = "B";
        Check(!preview.Valid, "Duplicate column mapping");
        preview.Map[1].Target = "H";
        b.Append(preview);
        Check(b.Rows.Count == 5 && b.Rows[3].Number == "-03", "Incorrect TSV mapping");
        Near(198.849555921539, b.Rows[3].Drawing.Model?.Length);
        b.Rows[3].Checked = true;
        b.Rows[4].Checked = true;
        b.Filter("-04", "all");
        Check(b.Visible.Count == 1 && b.HiddenChecked == 1 && b.CheckedVisible == 1, "Hidden checkbox count");
        b.SaveView("Вид");
        b.Bulk("B", "90");
        Near(80, b.Rows[3].Resolved["B"]);
        Near(90, b.Rows[4].Resolved["B"]);
        b.Filter("", "all");
        b.ApplyView("Вид");
        Check(b.Visible.Count == 1, "Named view lost scope");
        b.Filter("", "all"); b.SavePattern("П-скоба");
        var dir = Directory.CreateTempSubdirectory("BendCalc-Group-");
        try
        {
            var p = Path.Combine(dir.FullName, "скобы.bcproj");
            b.Rows[1].Edit("B", "H - 2 mm");
            b.Rows[2].Edit("B", "H / 0");
            var csv = Path.Combine(dir.FullName, "скобы.csv");
            b.WriteCsv(csv);
            string output = File.ReadAllText(csv);
            Check(output.Contains("'=2+2") && output.Contains("BC-009") && output.Contains("H - 2 mm")
                  && output.Contains("198.849555921"), "CSV lost provenance, error or escaped text");
            var path = Path.Combine(dir.FullName, "ведомость.xlsx");
            b.WriteBook(path);
            var sheetNames = XlsxExchange.ReadSheetNames(path);
            Check(sheetNames.Single() == "Исполнения", "XLSX missing sheet");
            var table = XlsxExchange.Read(path, sheetNames.Single());
            Check(table.Rows.Count == 6 && table.Rows[3].Cells.Any(x => x.Value == "=2+2" && x.Kind == XlsxCellKind.Text),
                "Literal text became an executable formula");
            var header = table.Rows[0].Cells.Single(x => x.Value == "Заготовка, мм").Column;
            Check(table.Rows[1].Cells.Any(x => x.Column == header && x.Kind == XlsxCellKind.Number), "Missing numeric result");
            Check(table.Rows[3].Cells.All(x => x.Column != header || x.Kind != XlsxCellKind.Number), "Invalid blank exported as number");
            var mapped = b.PreviewSheet(table, true);
            Check(mapped.Valid && mapped.Count == 5, "Cannot map the exported sheet");
            var ignore = b.PreviewSheet(new("Лист", [
                new(1, [new(1, XlsxCellKind.Text, "B"), new(2, XlsxCellKind.Text, "H")]),
                new(2, [new(1, XlsxCellKind.FormulaOmitted, null), new(2, XlsxCellKind.Number, "50")])]), true);
            Check(!ignore.Valid && ignore.Map[0].Warning.Contains("Формула"), "Omitted formula silently inherited a value");
            ignore.Map[0].Target = "";
            Check(ignore.Valid && ignore.Map[0].Warning.Length > 0, "Only an informed explicit omission is allowed");
            w.SaveAs(p);
            var clone = new Workspace();
            clone.Open(p);
            var rows = clone.Batch.Rows;
            Check(rows.Count == 5 && rows[1].Raw("B") == "H - 2 mm" && !rows[2].IsValid &&
                clone.Batch.Views.Count == 1, "Batch persistence");
            rows[0].Checked = true;
            clone.Open(p);
            Check(clone.Batch.CheckedVisible == 0 && clone.Batch.HiddenChecked == 0, "Freshly opened document retained row marks");
            clone.Batch.ApplyPattern("П-скоба");
            Check(clone.Batch.Rows.Count == 0 && clone.Batch.Common.Single(x => x.Key == "H").Text == "52",
                "Reusable sheet pattern lost common settings");
            clone.Undo();
            Check(clone.Batch.Rows.Count == 5, "Undo did not restore batch");
        }
        finally { dir.Delete(recursive: true); }
        w.NewDocument();
        w.SelectedLayout = w.Layouts.Single(l => l.Basis == "outer");
        w.Blank.AddAllowance();
        var allowance = w.Blank.Allowances[0];
        allowance.Id = "A"; allowance.Purpose = "Торец"; allowance.Basis = "Карта 3";
        allowance.Operation = "Рез"; allowance.Length = "1,5";
        Check(w.BeginBatch(), "Valid blank refused");
        Near(w.Blank.Result!.BlankLengthMm!.Value, b.Rows[0].Blank?.BlankLengthMm);
        b.Rows[0].Edit("a1", "2 mm");
        Near(200.849555921539, b.Rows[0].Blank?.BlankLengthMm);
        b.Rows[0].Edit("W", "18");
        Check(!b.Rows[0].IsValid, "Outer dimensions treated as tangents");
        w.NewDocument();
        w.SelectForm("GEO-T02"); w.BeginBatch();
        b.Rows[0].Edit("alpha", "30 deg + 30 deg");
        Near(w.Drawing.Model!.Length, b.Rows[0].Drawing.Model?.Length);
        w.NewDocument();
        foreach (var t in w.Catalog)
        {
            w.SelectForm(t.Id);
            w.Mirror = true; w.Reverse = true;
            foreach (var scheme in w.Layouts.Where(l => l.Variant == w.SelectedLayout!.Variant))
            {
                w.SelectedLayout = scheme;
                Check(w.BeginBatch() && b.Rows.Single().IsValid, $"Cannot start batch for {t.Id} / {scheme.Basis}");
                Near(w.Drawing.Model!.Length, b.Rows.Single().Drawing.Model?.Length);
            }
        }
        w.NewDocument();
        foreach (var shape in new[] { "Rectangle", "Hexagon" })
        {
            w.SectionName = shape;
            foreach (var field in w.SectionFields)
                field.Text = field.Key switch { "size" => "6", "height" => "4", _ => "12" };
            Check(w.BeginBatch() && b.Rows.Single().IsValid, "Group lost section " + shape);
            Near(w.Drawing.Model!.Length, b.Rows.Single().Drawing.Model?.Length);
        }
        w.NewDocument();
        b.Filter("xxx", "invalid"); w.NewDocument();
        Check(b.Query == "" && b.FilterKey == "all", "Fresh document inherited the previous filter");
        var timer = Stopwatch.StartNew();
        b.Range("H", "40", "0,25", "1000");
        timer.Stop();
        Check(b.Rows.Count == 1000 && b.Rows.All(x => x.IsValid), "Thousand-row regeneration failed");
        Near(289.75, b.Rows[^1].Resolved["H"]);
        Console.WriteLine($"INFO Batch 1000 P-brackets (no UI/export): {timer.ElapsedMilliseconds} ms");
    }
}
