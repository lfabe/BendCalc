using System.Text.Json.Nodes;
using BendCalc.Desktop.Presentation;
using BendCalc.Optimization;

internal static partial class Program
{
    static async Task BatchCutChecks()
    {
        await LostOrderProvenance();
        var w = new Workspace();
        var table = w.Batch;
        var order = w.Cutting;
        var b = w.Blank;
        b.MaterialKey = "aurubis.cu-etp";
        b.AddAllowance();
        var extra = b.Allowances.Single();
        extra.Id = "END"; extra.Length = "1,75"; extra.Basis = "Карта 7"; extra.Purpose = "Торец"; extra.Operation = "Отрезка";
        Check(w.BeginBatch(), "Batch start failed");
        BatchRow First() => table.Rows[0];
        First().Designation = "СР.01"; First().Number = "А"; First().Quantity = "02";
        table.Duplicate(); table.Selected!.Number = "Б"; table.Selected.Quantity = "3";
        table.Selected.Edit("d", "8"); table.Selected.Edit("a1", "2,25");
        table.Duplicate(); table.Selected!.Number = "В"; table.Selected.Quantity = "2,1";
        table.Duplicate(); table.Selected!.Number = "Г"; table.Selected.Quantity = "2"; table.Selected.Edit("H", "-1");
        table.Duplicate(); table.Selected!.Number = "Д"; table.Selected.Quantity = "1"; table.Selected.Edit("H", "53");
        table.Selected.Designation = "Скрыто";
        table.MarkVisible(true);
        table.Filter("СР.01", "all");
        var p = w.PrepareBatchTransfer();
        Check(p.Added == 2 && p.Skipped == 2 && p.Rows.Count == 4 && p.Hidden == 1 && !p.NeedsMaterial,
            "Hidden, failing or unmarked row included");
        Check(!p.CanApply && !order.HasData && p.Rows.All(r => !string.IsNullOrWhiteSpace(r.Action)),
            "A preview is not an approval");
        static bool Rejected(BatchCutTransfer transfer)
        {
            try { transfer.Apply(); return false; }
            catch (InvalidOperationException) { return true; }
        }
        Check(Rejected(p), "Unconfirmed import applied");
        p.Confirmed = true; Check(p.CanApply, "Could not approve preview");
        table.Rows[1].Checked = false;
        Check(Rejected(p) && !order.HasData, "Stale selection applied");
        table.Rows[1].Checked = true;
        p = w.PrepareBatchTransfer(); p.Confirmed = true;
        First().Quantity = "2"; Check(Rejected(p), "Stale group source applied");
        p = w.PrepareBatchTransfer(); p.Confirmed = true;
        order.Kerf = "1,5"; Check(Rejected(p), "Stale target job overwritten");
        p = w.PrepareBatchTransfer(); p.Confirmed = true; p.Apply();
        Check(order.Demands.Count == 2 && order.Demands.All(d => d.IsLinked && d.Confirmed && !d.IsStale) &&
            order.Demands.Select(d => d.Quantity).SequenceEqual(["2","3"]), "Group quantity or origin lost");
        for (int i = 0; i < 2; ++i)
        {
            var source = table.Rows[i];
            var row = order.Demands[i];
            Check(row.Length == Numbers.Raw(source.Blank!.BlankLengthMm!.Value) && row.Length != source.Length &&
                row.Material.Contains("aurubis.cu-etp") && row.Condition == source.Blank.Density!.State &&
                row.Source.Contains("blank.additive") && row.Id.Contains(source.Designation) && row.Id.Contains(source.Number),
                "Transfer used rounded centerline, wrong key, or invented identity");
            Check(row.Profile == (i == 0 ? "Круг Ø6" : "Круг Ø8"), "Stock profile not from resolved row");
        }
        var firstBlank = First().Blank!;
        string Key(string name, string id) => BatchCutCandidate.StockMaterial(firstBlank with
            { Density = firstBlank.Density! with { Designation = name, Id = id } });
        Check(Key("A [B", "C") != Key("A", "B [C"), "Material key delimiter collision");
        var validLength = order.Demands[0].Length;
        order.Demands[0].Length = "1"; order.Demands[0].Quantity = "93";
        Check(order.Demands[0].Length == validLength && order.Demands[0].Quantity == "2", "Edited managed snapshot");
        p = w.PrepareBatchTransfer();
        Check(p.Added == 0 && p.Unchanged == 2 && p.Skipped == 2 && !p.CanApply, "Repeated transfer duplicated demand");
        w.Undo(); Check(order.Demands.Count == 0 && order.Kerf == "1,5", "Transfer not undoable as one operation");
        w.Redo(); Check(order.Demands.Count == 2 && !order.HasStaleSources, "Redo broke links");

        order.Threshold = "25";
        for (int i = 0; i < 2; ++i)
        {
            Check(order.AddMatchingStock(i), "Cannot create matching stock draft");
            var bar = order.Stock[i]; var row = order.Demands[i];
            Check(bar.Material == row.Material && bar.Condition == row.Condition && bar.Profile == row.Profile &&
                bar.Price == "" && bar.Length == "" && bar.Quantity == "", "Inventory was invented");
            bar.Id = "s" + i; bar.Length = "1000"; bar.Quantity = "1"; bar.Price = "35,7";
        }
        await order.CalculateAsync();
        Check(order.Result?.Status == CuttingStatus.Optimal && order.Bars.Count == 2 &&
            order.Bars.Sum(x => x.Bar.Pieces.Count) == 5 &&
            order.Bars.All(x => x.Bar.Pieces.Select(q => q.DemandId).Distinct().Count() == 1), "Mixed different profiles");
        var map = order.Result;
        table.Rows[^1].Quantity = "8";
        Check(!order.HasStaleSources && ReferenceEquals(map, order.Result), "Unrelated edit invalidated accepted rows");
        First().Edit("H", "63,2");
        Check(order.HasStaleSources && order.Demands[0].IsStale && !order.Demands[0].Confirmed &&
            !order.Demands[1].IsStale && order.Result == null && order.Bars.Count == 0 && !order.CanRun,
            "Group edit left a stale plan");
        order.Demands[0].Confirmed = true;
        await order.CalculateAsync();
        Check(order.Result == null && !order.Demands[0].Confirmed, "Stale link manually approved");
        w.Undo(); Check(!order.HasStaleSources && order.CanRun && order.Result == null, "Restored state retains stale marker");
        w.Redo(); Check(order.HasStaleSources, "Redo wrongly cleared stale link");
        var dir = Directory.CreateTempSubdirectory("bc-batchcut-");
        try
        {
            var path = Path.Combine(dir.FullName, "Заказ.bcproj");
            w.SaveAs(path);
            var resumed = new Workspace(); resumed.Open(path);
            Check(resumed.Cutting.HasStaleSources && resumed.Cutting.Demands[0].IsStale && !resumed.IsDirty,
                "Reload lost stale marker");
            resumed.Batch.Rows[0].Checked = true;
            var patch = resumed.PrepareBatchTransfer();
            Check(patch.Updated == 1 && patch.Added == 0 && patch.Rows.Single().Action.Contains("Обновить"),
                "Existing managed row not explicitly updated");
            patch.Confirmed = true; patch.Apply();
            Check(resumed.Cutting.Demands.Count == 2 && !resumed.Cutting.HasStaleSources &&
                resumed.Cutting.Demands[0].Length != validLength, "Changed UID was appended instead of replaced");
            resumed.Save();
            var saved = new Workspace(); saved.Open(path);
            Check(!saved.Cutting.HasStaleSources && saved.Cutting.Demands.All(d => d.IsLinked && d.Confirmed),
                "Verified links were stale on open");
            var changed = JsonNode.Parse(File.ReadAllBytes(path))!;
            changed["data"]!["draft"]!["cut"]!["demands"]![0]!["quantity"] = "50";
            var modified = Path.Combine(dir.FullName, "Изменённая потребность.bcproj");
            File.WriteAllText(modified, changed.ToJsonString());
            try { saved.Open(modified); Check(false, "Modified order accepted despite archive mismatch"); }
            catch (ArchiveException) { Check(!saved.Cutting.HasStaleSources, "Archive mismatch replaced current document"); }
            var separate = new Workspace();
            separate.Open(modified, recalculate: true);
            Check(separate.Cutting.HasStaleSources && !separate.Cutting.CanRun && separate.NeedsNewPath,
                "Recalculation promoted an inconsistent order");
            saved.Batch.Rows[0].Number = "Б";
            saved.Batch.Rows[0].Checked = true;
            Check(saved.PrepareBatchTransfer().Skipped == 1 && saved.Cutting.HasStaleSources,
                "Changed ID collided with another managed demand");
            saved.Batch.DeleteSelected();
            Check(saved.Cutting.HasStaleSources, "Deletion unlinked a managed demand silently");
            saved.Cutting.DetachDemand(0);
            Check(!saved.Cutting.HasStaleSources && !saved.Cutting.Demands[0].IsLinked && !saved.Cutting.Demands[0].Confirmed,
                "Explicit manual conversion preserved approval");
            saved.Cutting.Demands[0].Length = "253,5";
            Check(saved.Cutting.Demands[0].Length == "253,5", "Detached length not editable");
        }
        finally { dir.Delete(true); }

        w.NewDocument(); w.BeginBatch();
        First().Checked = true;
        p = w.PrepareBatchTransfer();
        Check(p.NeedsMaterial && p.Skipped == 1 && !p.CanApply, "Anonymous blank got an implicit material");
        First().Designation = "Деталь";
        p = w.PrepareBatchTransfer(); p.Material = "Ст3"; p.Condition = "ГК";
        Check(p.Added == 1 && !p.CanApply, "Manual group key did not require review");
        p.Confirmed = true; p.Condition = "ХК"; Check(!p.CanApply && !p.Confirmed, "Approval survived a key change");
        p.Confirmed = true; p.Apply();
        Check(order.Demands.Single().Condition == "ХК" && order.Demands[0].Material == "Ст3", "Manual stock key lost");
        table.Duplicate(); table.MarkVisible(true);
        p = w.PrepareBatchTransfer(); p.Material = "Ст3"; p.Condition = "ХК";
        Check(p.Skipped == 2 && p.Added == 0, "Repeated designation accepted");
        table.Rows[1].Number = "B"; table.Rows[1].Quantity = "100000";
        p = w.PrepareBatchTransfer(); p.Material = "Ст3"; p.Condition = "ХК"; p.Confirmed = true;
        Check(!p.CanApply && p.Problem.Contains("100000"), "Aggregate order silently exceeds solver limit");
        table.Rows[1].Quantity = "1";
        order.LoadExample();
        p = w.PrepareBatchTransfer(); p.Material = "Ст3"; p.Condition = "ХК"; p.Confirmed = true;
        Check(!p.CanApply && Rejected(p) && order.IsExample, "Mixed training job and real batch");

        w.NewDocument();
        table.Range("H", "50", "0,01", BatchWorkspace.MaximumRows.ToString(System.Globalization.CultureInfo.InvariantCulture));
        table.MarkVisible(true); table.Bulk("$designation", "Группа");
        var stress = System.Diagnostics.Stopwatch.StartNew();
        p = w.PrepareBatchTransfer(); p.Material = "Сталь"; p.Condition = "ГК"; p.Confirmed = true;
        Check(p.Added == BatchWorkspace.MaximumRows && p.CanApply, "Supported size not transferable");
        p.Apply(); var duration = stress.ElapsedMilliseconds;
        var temp = Directory.CreateTempSubdirectory("bc-many-");
        try
        {
            var path = Path.Combine(temp.FullName, "Ведомость.bcproj");
            w.SaveAs(path);
            var loaded = new Workspace(); loaded.Open(path);
            Check(!loaded.Cutting.HasStaleSources && loaded.Cutting.Demands.Count == BatchWorkspace.MaximumRows,
                "Reload changed large verified order");
            Console.WriteLine($"INFO Batch to cut {p.Added} rows: {duration} ms; project {new FileInfo(path).Length} bytes.");
        }
        finally { temp.Delete(true); }
        w.NewDocument(); w.Blank.MaterialKey = "am.mbq"; w.BeginBatch();
        First().Checked = true; First().Designation = "не входит";
        p = w.PrepareBatchTransfer();
        Check(!p.NeedsMaterial && p.Skipped == 1 && !p.CanApply && p.Rows[0].Action.Contains("материал"),
            "Out-of-scope material automatically applied");
        var oldCommon = table.Common.First();
        w.NewDocument(); w.BeginBatch();
        var original = table.Common.First().Text; oldCommon.Text = "8";
        Check(table.Common.First().Text == original && First().Resolved[table.Common.First().Key] != 8,
            "Stale group editor modified a different document");
    }

    private static async Task LostOrderProvenance()
    {
        var root = Directory.CreateTempSubdirectory("bc-lost-origin-");
        try
        {
            var path = Path.Combine(root.FullName, "stale.bcproj");
            var w = new Workspace(); w.BeginBatch();
            var source = w.Batch.Rows.Single();
            source.Designation = "P1"; source.Number = "А"; source.Quantity = "2"; source.Checked = true;
            var transfer = w.PrepareBatchTransfer();
            transfer.Material = "Ст3"; transfer.Condition = "ГК"; transfer.Confirmed = true; transfer.Apply();
            var c = w.Cutting; c.Kerf = "1"; c.Threshold = "25";
            Check(c.AddMatchingStock(0), "Stock fixture missing");
            var stock = c.Stock[0]; stock.Id = "S1"; stock.Length = "1000"; stock.Price = "5"; stock.Quantity = "1";
            await c.CalculateAsync();
            Check(c.Result?.Status == CuttingStatus.Optimal, "Missing original verified plan");
            source.Quantity = "3";
            Check(c.HasStaleSources && c.Demands.Single().Quantity == "2", "Source edit not detected");
            w.SaveAs(path);
            var baseline = File.ReadAllBytes(path);
            var probe = new Workspace();
            probe.Dimensions[0].Text = "45,";
            foreach (string erased in new[] { "batch", "origin", "absent", "clear", "intact" })
            foreach (string stamp in new[] { "intact", "remove", "clear", "counter" })
            {
                if (erased == "intact" && stamp == "intact") continue;
                var changed = JsonNode.Parse(baseline)!["data"]!;
                var demand = changed["draft"]!["cut"]!["demands"]![0]!.AsObject();
                if (erased == "batch") demand["origin"]!["batch"] = null;
                if (erased == "origin") demand["origin"] = null;
                if (erased == "absent") demand["origin"]!.AsObject().Remove("batch");
                if (erased == "clear") demand.Remove("origin");
                var archive = changed["archive"]!.AsObject();
                if (stamp == "remove") archive.Remove("batchCut");
                if (stamp == "clear") archive["batchCut"] = null;
                if (stamp == "counter") archive["batchCut"]!["count"] = 0;
                var file = Path.Combine(root.FullName, erased + "-" + stamp + ".bcproj");
                File.WriteAllText(file, changed.Root.ToJsonString());
                foreach (bool recalculate in new[] { false, true })
                {
                    try
                    {
                        probe.Open(file, recalculate: recalculate);
                        await probe.Cutting.CalculateAsync();
                        Check(false, $"Lost provenance silently accepted: {erased}/{stamp}/{recalculate}; {probe.Cutting.Result?.Status}");
                    }
                    catch (ArchiveException archiveFault)
                    {
                        Check(!archiveFault.CanRecalculate && archiveFault.Message.Contains("BC-013") &&
                            probe.Dimensions[0].Text == "45," && probe.Cutting.Demands.Count == 0,
                            $"Unsafe recovery offered for {erased}/{stamp}/{recalculate}");
                    }
                }
            }
            var original = new Workspace();
            original.Open(path); await original.Cutting.CalculateAsync();
            Check(original.Cutting.HasStaleSources && original.Cutting.Result == null && !original.Cutting.CanRun,
                "Intact stale order accepted as current");
        }
        finally { root.Delete(true); }
    }
}
