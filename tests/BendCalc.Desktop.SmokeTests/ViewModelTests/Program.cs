using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Projects;
using BendCalc.Calculations;
using System.Text.Json;
using System.Reflection;

internal static partial class Program
{
    static int count;

    static void Check(bool condition, string message)
    {
        count++;
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Near(double expected, double? actual) =>
        Check(actual is double value && Math.Abs(value - expected) < 1e-8, $"Expected {expected} but got {actual}");

    static void Main()
    {
        static double? Parse(string s) => Numbers.Parse(s);
        Near(3.75, Parse("3,75"));
        Near(3.75, Parse("3.75"));
        Near(-1.01, Parse(" -1.01 "));
        Near(1e-5, Parse("1E-05"));
        foreach (var text in new[] { "", " ", "-", "1,", "1.2,3", "NaN", "∞", "2e999", "1 200", "1,2,3" })
            Check(Parse(text) == null, "Invalid numeric draft accepted: " + text);
        Geometry();
        OnboardingChecks();
        Projects();
        Methods();
        BlankChecks();
        BatchChecks();
        ReportChecks();
        DocumentationChecks();
        HelpQuickChecks();
        HelpDiagramDataChecks();
        var visualControl = new HelpPage("Коротко о гибе", "Формула расчёта подробно.") { Id = "test-nonexistent" };
        Check(Help.DetailMatch(visualControl, "формула") &&
            !Help.DetailMatch(visualControl, " ") &&
            !Help.DetailMatch(visualControl, "коротко"), "Search match hidden in article details was not identified.");

        DxfChecks();
        WindingChecks();
        SpatialChecks();
        TechnologyChecks();
        OutputChecks();
        BatchCutChecks().GetAwaiter().GetResult();
        CutChecks().GetAwaiter().GetResult();
        Console.WriteLine($"PASS Desktop presentation: {count} checks");
    }

    static void Geometry()
    {
        var w = new Workspace();
        Field Size(string key) => w.Dimensions.Single(f => f.Key == key);
        Near(198.849555921539, w.Drawing.Model?.Length);
        Check(!w.IsDirty, "New default considered dirty.");
        Check(w.Drawing.Dimensions.Single(d => d.Input.Key == "H").Ids.Count == 2, "Symmetric height lost one leg.");
        Size("H").Text = "50,125";
        Near(199.099555921539, w.Drawing.Model?.Length);
        Check(w.IsDirty && w.CanUndo, "No edit history");
        foreach (var bad in new[] { "51,", "", "NaN", "-4" })
        {
            Size("H").Text = bad;
            Check(w.Drawing.Model is null && w.Drawing.Length == "—" && w.Drawing.Terms.Count == 0,
                "Stale results remain after invalid input");
            Check(w.Drawing.Diagnostics.Count >= 1, "Missing drafting warning");
        }
        w.Undo();
        Check(Size("H").Text == "NaN", "Undo did not restore raw text");
        w.Redo();
        Check(Size("H").Text == "-4", "Redo changed incomplete draft");
        w.NewDocument();
        w.SelectedLayout = w.Layouts.Single(x => x.Basis == "outer");
        Near(98, Numbers.Parse(Size("W").Text));
        Near(59, Numbers.Parse(Size("Hout").Text));
        Size("Rin").Choice = "Rout";
        Near(9, Numbers.Parse(Size("Rout").Text));
        Near(198.849555921539, w.Drawing.Model?.Length);
        Size("W").Text = "18";
        Check(w.Drawing.Diagnostics.Any(x => x.Code == "BC-005"), "Impossible bracket not detected");
        w.Undo();
        w.Mirror = true;
        w.Reverse = true;
        Near(198.849555921539, w.Drawing.Model?.Length);
        w.EditAsChain();
        Near(198.849555921539, w.Drawing.Model?.Length);
        Check(w.IsChain && w.Links.Count == 5, "No editable chain");
        var first = w.Links[0];
        first.Included = false;
        Check(w.Drawing.Model?.IsPartial == true, "Unlabelled subtotal");
        Near(148.849555921539, w.Drawing.Model?.IncludedLength);
        w.CopyLink(first.Id);
        Check(w.Links.Count == 6 && w.Links.Select(x => x.Id).Distinct().Count() == 6, "ID collision");
        var copy = w.Links[1].Id;
        w.MoveLink(copy, 1);
        Check(w.Links[2].Id == copy, "Copy did not move");
        w.RemoveLink(copy);
        Check(w.Links.Count == 5 && !w.Links.Single(x => x.Id == first.Id).Included, "Dropped exclusion");
        w.Closed = true;
        Check(w.Drawing.Diagnostics.Any(x => x.Code == "BC-006"), "Silently closed an open path");
        w.NewDocument();
        foreach (var form in w.Catalog)
        {
            w.SelectForm(form.Id);
            var length = w.Drawing.Model?.Length ?? throw new InvalidOperationException(form.Id + ": failed default");
            foreach (var layout in w.Layouts)
            {
                w.SelectedLayout = layout;
                if (layout.Variant == "equalLegs")
                {
                    Check(Size("H").Text == "" && w.Drawing.Model is null, "U-leg was invented");
                    Size("H").Text = "30";
                    Near(length + 60, w.Drawing.Model?.Length);
                }
                else Near(length, w.Drawing.Model?.Length);
            }
        }
        w.SelectForm("GEO-T02");
        Size("alpha").Choice = "beta";
        Near(120, Numbers.Parse(Size("beta").Text));
        Check(Help.Search("BC-005").Any() && Help.Search("радиус").Any(), "Help search unavailable");
    }

    static void Projects()
    {
        var directory = Directory.CreateTempSubdirectory("BendCalc-UI-");
        try
        {
            var path = Path.Combine(directory.FullName, "скоба.bcproj");
            var a = new Workspace();
            var b = new Workspace();
            a.Dimensions[0].Text = "50,";
            a.SaveAs(path);
            b.Open(path);
            Check(!a.IsDirty && !b.IsDirty && b.Drawing.Model == null && b.Dimensions[0].Text == "50,",
                "Invalid draft round-trip");
            a.Dimensions[0].Text = "50";
            a.EditAsChain();
            a.Links[^1].Included = false;
            a.Save();
            var c = new Workspace();
            c.Open(path);
            Check(c.IsChain && !c.Links[^1].Included && c.Drawing.Model?.IsPartial == true,
                "Current chain result not reconstructed");
            b.Dimensions[0].Text = "333";
            try { b.Save(); Check(false, "Overwrote concurrent edit"); }
            catch (ProjectConflictException) { Check(b.IsDirty, "Conflict lost edits"); }
            c.Open(path, backup: true);
            Check(c.NeedsNewPath && c.Dimensions[0].Text == "50,", "Backup not recovered as copy");
            File.WriteAllText(path, "broken");
            try { b.Open(path, backup: true); Check(false, "Unverified recovery silently replaced the current draft"); }
            catch (UnverifiedBackupException fault)
            {
                Check(b.Dimensions[0].Text == "333" && fault.Message.Contains("не подтверждено"),
                    "Backup request lost edits or hid unverified status");
                c.Open(path, backup: true, approvedBackup: fault.Fingerprint);
                Check(c.NeedsNewPath && c.IsDirty && c.Dimensions[0].Text == "50,",
                    "Unverified backup must be recovered only as a new document");
                try { c.Open(path, backup: true, approvedBackup: "not-the-approved-candidate"); Check(false, "Wrong approval reused"); }
                catch (UnverifiedBackupException) { Check(c.NeedsNewPath, "Candidate switched silently"); }
            }
            var incompatible = Path.Combine(directory.FullName, "other.bcproj");
            new ProjectStore().Create(incompatible, Guid.NewGuid(), JsonSerializer.SerializeToElement(new { foo = "x" }));
            try { b.Open(incompatible); Check(false, "Accepted unrelated data"); }
            catch (FormatException) { Check(b.Dimensions[0].Text == "333", "Bad file destroyed current document"); }
        }
        finally { directory.Delete(recursive: true); }
    }

    static void Methods()
    {
        var w = new Workspace();
        foreach (var method in w.Methods)
        {
            w.ActiveMethod = method;
            Check(w.Evaluation.Values.Count == 0, "Implicit coefficients supplied");
            w.LoadExample();
            Check(w.Evaluation.Values.Count > 0 && w.Evaluation.IsExample, "Unmarked or broken example " + method.Id);
            if (method == CalculationMethods.SheetK) Near(96.398229715026, w.Evaluation.Values[0].Number);
            if (method == CalculationMethods.TubeGeometry) Near(2, w.Evaluation.Values[0].Number);
            if (method == CalculationMethods.Springback)
            {
                Near(77.8, w.Evaluation.Values[0].Number);
                w.MethodFields.Single(x => x.Key == "target").Text = "95";
                Check(w.Evaluation.Values.Count == 0, "Extrapolated springback");
            }
            w.MethodFields[0].Text = "";
            Check(w.Evaluation.Values.Count == 0 && w.Evaluation.Diagnostics.Count > 0, "Stale technology value");
        }
    }
}
