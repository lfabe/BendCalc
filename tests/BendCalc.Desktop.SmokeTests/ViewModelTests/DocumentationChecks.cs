using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;

internal static partial class Program
{
    static void DocumentationChecks()
    {
        var lesson = Help.Search("расчет скобы").FirstOrDefault();
        Check(lesson is { Id: "tutorial" } && lesson.Text.Contains("Пройти обучение"),
            "The first-run tutorial must be discoverable by task, including without ё.");
        var sample = new BracketPractice().Submit("6", "3", "50", "80");
        Check(sample is { Completed: true, Length: not null, Arcs: not null } &&
            lesson!.Text.Contains(Numbers.Display(sample.Length.Value)) &&
            lesson.Text.Contains(Numbers.Display(sample.Arcs.Value)),
            "The tutorial and the geometry engine disagree.");

        var pages = Help.All;
        Check(pages[0].Id == "start" && Help.Search(null).SequenceEqual(pages) &&
            Help.Search(" \t\n ").SequenceEqual(pages), "Empty search changed the contents order.");
        Check(Help.Find(null) is null && Help.Find(" ") is null && Help.Find("BC-00") is null &&
            Help.Search("zzzzнеттакойтемыqqqq").Count == 0, "Unknown topic fell back to unrelated advice.");
        Check(pages.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == pages.Count,
            "Duplicate topic ID.");
        foreach (var page in pages)
        {
            Check(!string.IsNullOrWhiteSpace(page.Category) && !string.IsNullOrWhiteSpace(page.Title) &&
                !string.IsNullOrWhiteSpace(page.Text), "Incomplete article " + page.Id);
            Check(Help.Find(" " + page.Id.ToLowerInvariant() + " ") == page &&
                Help.Search(page.Id).FirstOrDefault() == page, "Unreachable topic " + page.Id);
            Check(page.Related.Count >= 2 && page.Related.Distinct().Count() == page.Related.Count &&
                page.Related.All(id => id != page.Id && Help.Find(id)?.Id == id),
                "Unresolved, repeated or self-referencing link on " + page.Id);
        }

        string[] routes = ["start", "tutorial", "geometry", "bases", "section", "chain", "output", "blank",
            "density", "allowances", "batch", "batch.import", "batch.cut", "cut", "coordinates", "templates",
            "sheet", "profiles", "methods", "technology", "winding", "spatial", "dxf", "report", "projects",
            "status", "keyboard"];
        foreach (var id in routes) Check(Help.Find(id)?.Id == id, "Missing F1 topic: " + id);

        for (var i = 1; i <= 16; i++)
        {
            var id = $"BC-{i:000}";
            var page = Help.Find(id);
            Check(page != null && page.Title.StartsWith(id, StringComparison.Ordinal) &&
                page.Text.Contains("Причина") && page.Text.Contains("Что сделать"),
                "Missing cause or recovery action for " + id);
        }
        string[] cutCodes = ["CUT_CURRENCY", "CUT_GROUP_LIMIT", "CUT_ID", "CUT_INCOMPATIBLE",
            "CUT_KERF", "CUT_KEY", "CUT_LENGTH", "CUT_LIMIT", "CUT_NODE_LIMIT", "CUT_OBJECTIVE",
            "CUT_PRECISION", "CUT_QUANTITY", "CUT_ROW", "CUT_RULE", "CUT_SIZE", "CUT_STATE",
            "CUT_STOCK", "CUT_TRIM", "CUT_UNFILLED"];
        foreach (var id in cutCodes)
            Check(Help.Find(id) is { } entry && entry.Text.Contains("Что сделать"), "Missing recovery for " + id);

        Check(Help.Find("status")!.Text.Contains("Справка: BC-005") &&
            Help.Search("Справка: BC-005").FirstOrDefault()?.Id == "BC-005",
            "The displayed diagnostic link must lead to its own article.");
        var work = new Workspace();
        foreach (var form in TemplateCatalog.All)
        {
            work.SelectForm(form.Id);
            var page = Help.Find(form.Id);
            Check(work.Drawing.Model is { } shape &&
                page?.Text.Contains($"Осевая длина: {Numbers.Display(shape.Length)} мм") == true,
                "Control length does not match the default drawing for " + form.Id);
            Check(page != null && page.Title.Contains(form.Name) && page.Text.Contains(form.Version) &&
                form.Layouts.All(layout => page.Text.Contains(new LayoutChoice(layout).Name)) &&
                form.Defaults.All(pair => page.Text.Contains(Labels.Name(pair.Key)) &&
                    page.Text.Contains(Numbers.Raw(pair.Value))), "Missing template data " + form.Id);
        }
        foreach (var card in Workspace.Cards)
        {
            var page = Help.Find(card.Id);
            string[] required = [card.Version, card.Inputs, card.Outputs, card.Formula, card.Applicability,
                card.ReferenceCase, card.Verification, card.Source];
            Check(page != null && page.Title.Contains(card.Name) && required.All(x => page.Text.Contains(x)),
                "Method, original limitations or source lost: " + card.Id);
        }

        (string Query, string Expected)[] queries =
        [
            ("  РАСЧЁТ\tскобы  ", "tutorial"), ("пройти обучение", "tutorial"),
            ("bc‑005", "BC-005"), ("ВС 005", "BC-005"), ("bc005", "BC-005"),
            ("geo–t03", "GEO-T03"), ("Rin касания", "bases"), ("ориентация сечения", "section"),
            ("погонная масса", "density"), ("шаг винта", "winding"), ("карта гибки", "spatial"),
            ("формулы XLSX", "batch.import"), ("перенос в раскрой", "batch.cut"), ("пропил", "cut"),
            ("K-фактор", "methods"), ("версия шаблона", "templates"), ("восстановить проект", "projects"),
            ("Ctrl+U", "output"), ("Ctrl+P", "report"), ("выбор слоя", "dxf"), ("калибровка", "profiles")
        ];
        foreach (var (query, expected) in queries)
            Check(Help.Search(query).Take(3).Any(p => p.Id == expected), $"No useful result for {query} ({expected})");
        Check(Help.Search("радиус   неттакогослова").Count == 0, "Search should match all entered terms.");
        var outside = new Workspace();
        outside.SelectedLayout = outside.Layouts.Single(l => l.Basis == "outer");
        var bases = Help.Find("bases")!.Text;
        foreach (var key in new[] { "W", "Hout" })
        {
            var field = outside.Dimensions.Single(f => f.Key == key);
            Check(bases.Contains(key + " = " + field.Text + " мм"), "Incorrect outside dimension: " + key);
        }
    }
}
