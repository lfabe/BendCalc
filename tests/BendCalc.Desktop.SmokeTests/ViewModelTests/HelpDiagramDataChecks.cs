using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;

internal static partial class Program
{
    static void HelpDiagramDataChecks()
    {
        HelpDiagram Diagram(string id) => HelpDiagrams.For(Help.Find(id) ??
            throw new InvalidOperationException("Missing article: " + id)) ??
            throw new InvalidOperationException("Missing illustration: " + id);

        string[] mainIds = ["tutorial", "bases", "chain", "section", "sheet", "spatial", "cut", "dxf", "coordinates"];
        var drawings = mainIds.Select(Diagram).ToArray();
        Check(drawings.Select(d => string.Join("|", d.Strokes.Select(s => s.Data))).Distinct().Count() == mainIds.Length,
            "An illustration reused unrelated drawing content.");
        foreach (var page in Help.All)
        {
            var item = HelpDiagrams.For(page);
            if (item is null) continue;
            Check(!string.IsNullOrWhiteSpace(item.Alt) && !string.IsNullOrWhiteSpace(item.Caption) &&
                item.Strokes.Count >= 3 && item.Labels.Count >= 2, "Incomplete illustration " + page.Id);
            Check(item.Labels.All(l => double.IsFinite(l.X) && double.IsFinite(l.Y) &&
                l.X is >= 0 and <= 640 && l.Y is >= 0 and <= 260 && !string.IsNullOrWhiteSpace(l.Text)),
                "Illustration label outside its design frame: " + page.Id);
        }
        foreach (var item in TemplateCatalog.All)
            Check(Diagram(item.Id).Strokes.Count > 0, "Missing formed profile: " + item.Id);
        static string Readings(HelpDiagram d) => d.Alt + " " + string.Join(" ", d.Labels.Select(x => x.Text));
        Check(Readings(Diagram("tutorial")).Contains("198,8496", StringComparison.Ordinal) &&
            Readings(Diagram("sheet")).Contains("96,3982", StringComparison.Ordinal),
            "The example illustration does not expose its control result.");
    }
}
