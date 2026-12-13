using System.Collections.Immutable;
using BendCalc.Calculations;
using BendCalc.Technology;
using static BendCalc.Technology.TechnologyEstimates;

namespace BendCalc.Desktop.Presentation;

/// <summary>Fixed-point application forms. All thresholds and decisions come from TechnologyEstimates.</summary>
internal static class TechnologyPresenter
{
    private const string Limits = "Положительные размеры в мм: 0,001…1 000 000, до шести десятичных знаков. " +
        "Ввод без разделения тысяч и без экспоненты. Результат не служит разрешением на работу.";
    private static MethodCard Card(MethodEvidence evidence, string name, string inputs, string outputs,
        string formula, string check, string sourceLinks = "") =>
        new(evidence.Id, evidence.Version, name, inputs, outputs, formula, evidence.Applicability,
            evidence.Source + sourceLinks, Limits, check);

    internal static readonly MethodCard Air = Card(AirEvidence, "Воздушная V-гибка · усилие, полка и раскрытие",
        "Мягкая сталь; поворот ±90°. t — толщина; V — фактическое раскрытие (не меньше 5t); L — рабочая длина гиба. " +
        "Rm — временное сопротивление разрыву, не предел текучести, в МПа (0,001…10 000).",
        "Усилие в кН. Ориентировочные полка, внутренний радиус и раскрытие в мм. " +
        "8t не заменяет введённое V. 0,16V — ожидаемый радиус, не допустимый минимум.",
        "F ≈ 1,42 · Rm · t² · L / (1000 · V); bмин ≈ 0,77V; Ri ≈ 0,16V; Vор ≈ 8t.",
        "t = 2; V = 16; L = 1250 мм; Rm = 420 МПа → 186,375 кН; 12,32; 2,56; 16 мм.",
        ".\nhttps://www.bystronic.com/usa/en-us/news/190502-rules-press-brake-tool-selection\n" +
        "https://selmach.com/wp-content/uploads/2018/11/Press-Brake-Tooling-Options.pdf#page=2");

    internal static readonly MethodCard Published = Card(PublishedRadiusEvidence,
        "Внутренний радиус детали · SSAB Strenx 700MC D/E",
        "Марка, состояние поставки, направление линии гиба, толщина t и внутренний радиус детали Ri в мм, поворот ±90°.",
        "Сравнение Ri с опубликованным минимумом. При смене марки состояние нужно подтвердить заново.",
        "Ri ≥ c · t. c = 0,8 для 2,00…3,00; 1,2 для 3,01…6,00; 1,6 для 6,01…10,00 мм. Границы включены.",
        "SSAB Strenx 700MC D, исходное состояние, поперёк прокатки, t = 4 мм, 90° → Ri мин = 4,8 мм.");

    internal static readonly MethodCard Profile = Card(RadiusEvidence, "Радиусы детали, инструмента и V · своё правило",
        "Сопоставьте фактические условия и область одного правила из своего документа. " +
        "Укажите положительную величину поворота до 180° без знака. Множители размера: 0,001…1000.",
        "Три раздельных минимума в мм. Профиль задаёт пользователь; опубликованные значения SSAB не подставляются.",
        "Ri мин = c₁ · t; Rинстр мин = c₂ · t; Vмин = c₃ · t. Интервал толщин закрытый.",
        "Условный пример, не таблица производителя: t = 2 мм; множители 1,2; 0,9; 6 → 2,4; 1,8; 12 мм.",
        ". База измерений: https://www.ssab.com/en/support/how-to-process/how-to-bend/how-to-press-brake/" +
        "how-to-set-up-the-work-piece/recommendations");

    internal static readonly MethodCard Outside = Card(OutsideEvidence, "Отверстие · от наружной базы гиба",
        "C — расстояние от центра до наружной базы, d — диаметр, t — толщина; поворот ±90°. " +
        "Если дана ось зоны гиба на развёртке, используйте другую форму.",
        "Расстояние до ближайшего края и ориентир поставщика в мм. Отрицательное расстояние означает выход за базу.",
        "e = C − d/2; eрек = 4t; сравнение e ≥ eрек.",
        "C = 10,5; d = 5; t = 2 мм → e = 8 мм, равно 4t.",
        ".\nhttps://www.protolabs.com/media/roognect/sheet-metal-tolerances-one-pager-2.pdf#page=5");

    internal static readonly MethodCard Flat = Card(FlatEvidence, "Отверстие · зазор на развёртке",
        "C — расстояние от центра отверстия до оси зоны гиба (возможно 0); d — диаметр; BA — полная ширина зоны гиба.",
        "Зазор до границы зоны в мм. Ноль означает касание; отрицательный знак — пересечение. " +
        "Это проверка геометрии, а не правила поставщика.",
        "g = C − (d + BA)/2.",
        "C = 10; d = 6; BA = 4 мм → g = 5 мм. Для C = 1,5; d = 2; BA = 1 мм → касание.");

    internal static readonly ImmutableArray<MethodCard> All = [Air, Published, Profile, Outside, Flat];

    private static MethodInput List(string key, string label, string example, params Choice[] choices) =>
        new(key, label, "", example, false, Options: [new("", "Выберите значение…"), .. choices]);
    private static MethodInput Process(string prefix = "", string heading = "") => List(prefix + "process",
        heading + "Способ гибки", "AirV", new("AirV", "Воздушная V-гибка"), new("Bottoming", "До упора"),
        new("Coining", "Чеканка"), new("Other", "Другой процесс"));
    private static MethodInput[] Context(string prefix, string heading) =>
    [
        new(prefix + "grade", heading + "Марка стали", "", "Условная сталь", false, 120),
        new(prefix + "state", heading + "Состояние", "", "Учебное", false, 120),
        new(prefix + "orientation", heading + "Ориентация", "", "Поперёк", false, 120),
        new(prefix + "tool", heading + "Инструмент", "", "V16", false, 120),
        Process(prefix, heading),
        new(prefix + "turn", heading + "Модуль поворота", "°", "90")
    ];

    internal static IReadOnlyList<MethodInput> Fields(MethodCard m)
    {
        MethodInput turn = new("turn", "Поворот со знаком", "°", "90");
        MethodInput sheet = new("t", "t · Толщина листа", "мм", "2");
        if (m == Air) return
        [
            List("family", "Материал", "MildSteel", new("MildSteel", "Мягкая сталь"), new("Other", "Другой материал")),
            Process(), turn, sheet,
            new("v", "V · Раскрытие матрицы", "мм", "16"),
            new("length", "L · Рабочая длина гиба", "мм", "1250"),
            new("rm", "Rm · Временное сопротивление", "МПа", "420"),
            new("available", "Имеющаяся полка (необязательно)", "мм", "15", Optional: true),
            List("basis", "База полки и опирание", "OutsideVirtualApex",
                new("OutsideVirtualApex", "До наружной виртуальной вершины, опирание симметричное"),
                new("Tangency", "До касания"), new("Unspecified", "Другая база или неизвестное опирание")) with { Optional = true }
        ];
        if (m == Published) return
        [
            List("grade", "Марка по таблице SSAB", "Strenx700McD",
                new("Strenx700McD", "Strenx 700MC D"), new("Strenx700McE", "Strenx 700MC E")),
            List("delivery", "Материал в состоянии поставки?", "Yes", new("Yes", "Да, подтверждаю"),
                new("No", "Нет или неизвестно")),
            List("orientation", "Линия гиба относительно прокатки", "Across",
                new("Across", "Поперёк"), new("Along", "Вдоль")),
            sheet with { Example = "4" }, turn, new("ri", "Ri · Внутренний радиус детали", "мм", "4,8")
        ];
        if (m == Profile) return
        [
            sheet, .. Context("", "Деталь · "),
            new("record", "Правило · Идентификатор", "", "DEMO-14", false, 64),
            new("version", "Правило · Версия", "", "1", false, 64),
            new("source", "Правило · Источник множителей", "", "Учебный пример, не данные поставщика", false, 500),
            .. Context("rule.", "Правило · "),
            new("min", "Правило · От толщины", "мм", "1,5"),
            new("max", "Правило · До толщины", "мм", "2,5"),
            new("finished", "c₁ · Радиус готовой детали", "1", "1,2"),
            new("toolFactor", "c₂ · Радиус инструмента", "1", "0,9"),
            new("opening", "c₃ · Раскрытие", "1", "6")
        ];
        if (m == Outside) return
        [
            new("center", "C · От центра до наружной базы", "мм", "10,5"),
            new("diameter", "d · Диаметр отверстия", "мм", "5"), sheet, turn
        ];
        if (m == Flat) return
        [
            new("center", "C · От центра до оси зоны гиба", "мм", "10"),
            new("diameter", "d · Диаметр отверстия", "мм", "6"),
            new("ba", "BA · Ширина зоны гиба", "мм", "4")
        ];
        throw new ArgumentException("Неизвестная технологическая оценка.", nameof(m));
    }

    private static Output Value(string label, decimal exact, string unit = "мм") =>
        new(label, (double)exact, unit) { DecimalValue = exact };

    internal static MethodView Evaluate(MethodCard m, MethodDraft draft)
    {
        var s = draft.Inputs;
        Dictionary<string, decimal> numbers = [];
        MethodView Invalid(string code, MethodInput field, string text, string hint) =>
            new([], [new(code, field.Label, text, hint)], draft.IsExample, "");
        foreach (var item in Fields(m))
        {
            var text = s[item.Key];
            if (string.IsNullOrWhiteSpace(text))
            {
                if (item.Optional) continue;
                return Invalid("BC-001", item, "Нет значения.", "Задайте параметр явно или выберите демонстрационный пример.");
            }
            if (item.Options != null && !item.Options.Any(c => c.Key == text))
                return Invalid("BC-012", item, "Условие неизвестно.", "Выберите условие из списка.");
            if (!item.IsNumber) continue;
            if (CutParser.Exact(text) is not decimal value)
                return Invalid("BC-002", item, "Число не распознано без потери точности.", "Введите десятичное число без экспоненты.");
            numbers[item.Key] = value;
        }
        decimal N(string key) => numbers[key];
        T Pick<T>(string key) where T : struct, Enum => Enum.Parse<T>(s[key]);

        MethodView Result<T>(TechnologyOutcome<T> result, Func<T, Output[]> outputs,
            Func<T, string> status, Func<T, string> substitution) where T : class
        {
            if (result.Method.Id != m.Id || result.Method.Version != m.Version)
                throw new InvalidOperationException("Версия расчётного модуля не соответствует карточке.");
            var notices = result.Diagnostics.Select(issue => new Notice(issue.Code, m.Name, issue.Message, issue.Code switch
            {
                "BC-002" => "Проверьте единицы, диапазоны и точность исходных параметров.",
                "BC-008" => "Проверьте размер до оси зоны гиба и ширину BA.",
                "BC-011" => "Сверьте оценку с документацией и пробными гибами.",
                _ => "Сверьте способ гибки, размеры и условия применения методики."
            })).ToArray();
            if (result.Values is not { } value) return new([], notices, draft.IsExample, "");
            return new(outputs(value), notices, draft.IsExample, status(value))
            {
                Substitution = substitution(value),
                ResolvedSource = m == Profile ? "Множители из записи: " + result.Method.Source + "\n" + m.Source : null
            };
        }

        if (m == Air)
        {
            var basis = s["basis"] == "" ? FlangeBasis.Unspecified : Pick<FlangeBasis>("basis");
            decimal? available = numbers.TryGetValue("available", out var size) ? size : null;
            var result = AirBend(new(Pick<SheetFamily>("family"), Pick<BendProcess>("process"), N("turn"),
                N("t"), N("v"), N("length"), N("rm"), available, basis));
            return Result(result, x =>
                [Value("Оценка усилия", x.ForceKn, "кН"), Value("Минимальная полка · ориентир", x.MinimumFlangeMm),
                 Value("Ожидаемый Ri · не минимум", x.ExpectedInnerRadiusMm), Value("Ориентир V · не назначение", x.NominalOpeningMm)],
                _ => available == null ? "Оценка без сравнения полки" :
                    basis != FlangeBasis.OutsideVirtualApex ? "Полка не сравнивалась: другая база или условия опирания" :
                    result.Diagnostics.Any(d => d.Code == "BC-012") ? "Полка короче ориентира" : "Полка не короче ориентира",
                _ => $"F ≈ 1,42 × {s["rm"]} × {s["t"]}² × {s["length"]} / (1000 × {s["v"]}); " +
                    $"bмин ≈ 0,77 × {s["v"]}; Ri ≈ 0,16 × {s["v"]}; Vор ≈ 8 × {s["t"]}.");
        }
        if (m == Published)
        {
            return Result(PublishedFinishedRadius(new(Pick<PublishedSheetGrade>("grade"), Pick<RollingDirection>("orientation"),
                    N("t"), N("turn"), N("ri"), s["delivery"] == "Yes")),
                x => [Value("Минимальный Ri детали", x.MinimumInsideRadiusMm), Value("Указанный Ri детали", x.ActualInsideRadiusMm)],
                x => x.MeetsReference ? "Радиус не меньше ориентира SSAB" : "Радиус меньше минимума SSAB",
                x => $"Ri мин = {(x.MinimumInsideRadiusMm / N("t")).ToString("G29", Numbers.Russian)} × {s["t"]} мм. " +
                    $"Сравнение с Ri = {s["ri"]} мм.");
        }
        if (m == Profile)
        {
            RadiusScope Scope(string p) => new(s[p + "grade"], s[p + "state"], s[p + "orientation"], s[p + "tool"],
                Pick<BendProcess>(p + "process"), N(p + "turn"));
            var rule = new RadiusRule(s["record"], s["version"], Scope("rule."), N("min"), N("max"),
                N("finished"), N("toolFactor"), N("opening"), s["source"]);
            return Result(RadiusLimits(new(Scope(""), N("t"), [rule])),
                x => [Value("Минимум Ri детали", x.MinimumFinishedRadiusMm), Value("Минимум R инструмента", x.MinimumToolRadiusMm),
                    Value("Минимум V", x.MinimumOpeningMm)], _ => "Сравнение условий с одним пользовательским правилом",
                _ => $"Ri мин = {s["finished"]} × {s["t"]}; Rинстр мин = {s["toolFactor"]} × {s["t"]}; " +
                    $"Vмин = {s["opening"]} × {s["t"]}.");
        }
        if (m == Outside)
            return Result(OutsideHoleEdge(new(N("center"), N("diameter"), N("t"), N("turn"), HoleGuideline.ProtolabsOutside90)),
                x => [Value("До края от наружной базы", x.NearestEdgeDistanceMm), Value("Ориентир поставщика", x.ReferenceMinimumMm)],
                x => x.MeetsGuideline ? "Расстояние не меньше ориентира Protolabs" : "Расстояние меньше ориентира Protolabs",
                _ => $"e = {s["center"]} − {s["diameter"]}/2; eрек = 4 × {s["t"]}.");
        if (m == Flat)
            return Result(FlatHoleGap(new(N("center"), N("diameter"), N("ba"))),
                x => [Value("Зазор до границы зоны", x.SignedGapMm)],
                x => x.OverlapsZone ? "Пересечение зоны гиба" : x.SignedGapMm == 0 ? "Касание границы зоны" : "Вне зоны гиба",
                _ => $"g = {s["center"]} − ({s["diameter"]} + {s["ba"]})/2.");
        throw new ArgumentException("Неизвестная методика.", nameof(m));
    }
}
