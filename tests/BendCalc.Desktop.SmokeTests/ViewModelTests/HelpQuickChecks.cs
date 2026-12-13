using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;

internal static partial class Program
{
    static void HelpQuickChecks()
    {
        static string Summary(string id) => string.Join(' ', HelpQuick.For(Help.Find(id)!));
        static void Has(string id, params string[] fragments)
        {
            var summary = Summary(id);
            foreach (var fragment in fragments)
                Check(summary.Contains(fragment, StringComparison.OrdinalIgnoreCase),
                    $"Quick guide {id} lacks '{fragment}'.");
        }

        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (var page in Help.All)
        {
            string original = page.Text;
            var steps = HelpQuick.For(page);
            Check(steps.Count is >= 2 and <= 5, "Missing or excessive steps: " + page.Id);
            Check(steps.All(s => !string.IsNullOrWhiteSpace(s) && s == s.Trim() && s.Length <= 98 &&
                !s.Any(char.IsControl) && s[0] != '•'), "Step does not fit in one short paragraph: " + page.Id);
            var summary = string.Join(' ', steps);
            Check(summary.Length <= 300 && summary.Length < original.Length,
                "Quick guide should be shorter than the article: " + page.Id);
            Check(distinct.Add(summary), "Generic or duplicated summary: " + page.Id);
            Check(Help.Find(page.Id)?.Text == original && Help.Search(page.Id)[0].Id == page.Id,
                "Quick guide replaced the original article or broke search: " + page.Id);
        }

        var work = new Workspace();
        foreach (var form in TemplateCatalog.All)
        {
            work.SelectForm(form.Id);
            Has(form.Id, Numbers.Display(work.Drawing.Model!.Length) + " мм");
        }
        foreach (var method in Workspace.Cards)
        {
            var example = MethodPresenter.Run(method, MethodPresenter.New(method, true));
            var result = method == CalculationMethods.TubeGeometry
                ? example.Values.Single(v => v.Label == "Наружная стенка")
                : example.Values.First();
            Has(method.Id, Numbers.Display(result.Number));
            Check(Help.Find(method.Id)!.Text.Contains(method.Source), "Missing detailed source: " + method.Id);
        }

        var practice = new BracketPractice().Submit("6", "3", "50", "80");
        Has("tutorial", "Пройти обучение", "Рассчитать", Numbers.Display(practice.Length!.Value) + " мм");
        Has("bases", "98", "59", "6 мм");
        Has("allowances", "1,5", "201,8496 мм");
        Has("blank", "198,8496", "201,8496");
        Has("batch.cut", "видим", "отмеч");
        Has("sheet", "Касания", "Наружная вершина", "K", "BA", "BD", "96,3982 мм", "ширин");
        Has("spatial", "β", "α", "66,4159 мм");
        Has("dxf", "ASCII", "8 МиБ");
        Has("BC-005", "18 мм", "радиус");
        Has("CUT_NODE_LIMIT", "оптим");
        Has("projects", ".bak", "Из копии");
        Has("report", "Ctrl+P", "PDF", "HTML");
        var tutorial = Help.Find("tutorial")!;
        Check(Help.DetailMatch(tutorial, "  РАСЧЕТ \t 18,8496  "),
            "A match confined to the arc-length explanation must reveal details.");
        Check(!Help.DetailMatch(tutorial, "пройти обучение") && !Help.DetailMatch(tutorial, null),
            "Visible or empty queries must not expand the article.");
        Check(Help.Search("весь ли заказ размещен").Any(p => p.Id == "cut"),
            "A phrase in the quick instructions is not indexed.");
        Check(Help.Search("расчет скобы").First().Id == "tutorial" &&
            Help.Search("Справка: BC-005").First().Id == "BC-005", "Task search no longer opens the right article.");
    }
}
