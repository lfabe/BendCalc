using System.Collections.Immutable;

namespace BendCalc.Calculations;

/// <summary>Method definitions are offline; URLs are citations, not runtime dependencies.</summary>
public static class CalculationMethods
{
    private const string Version = "1.0.0";
    private const string Verification = "Расчётная модель. Сверка с численными примерами не подтверждает производство.";
    private const string SheetSource =
        "Autodesk Inventor 2014: K-Factor, https://help.autodesk.com/cloudhelp/2014/ENU/Inventor/files/GUID-2B82E54A-2A8A-4F99-8647-55405D373747.htm ; " +
        "Tube Form Solutions: How the calculator works, https://www.tubeformsolutions.com/press-brake-tonnage-calculator";
    private const string SheetInputs =
        "A, B — наружные полки до виртуальной вершины, t — толщина, Ri — внутренний радиус (мм); θ — поворот (рад).";
    private const string SheetOutputs =
        "OSSB — отступ каждой полки; прямые a, b; BA — длина гиба; BD — вычет; L — развёртка без припусков (мм).";
    private const string SheetScope =
        "Один гиб; t > 0, Ri ≥ 0, 0 < |θ| < π, обе полки ≥ OSSB, BA > 0. " +
        "Только совпавшие условия, размеры и направление гиба. Не применять при подгибе на 180°.";
    private const string SheetGeometryFormula =
        "OSSB = (Ri+t)·tan(|θ|/2); a = A−OSSB; b = B−OSSB; L = a+b+BA = A+B−BD.";
    private const string SheetExample =
        "ADR-0001 G0: A=40; B=60; Ri=t=2 мм; θ=π/2 рад; K=0,4; BA=1,4π; BD=8−1,4π; L=92+1,4π мм.";
    private const string TubeSource =
        "Tube Form Solutions: Tube Bending Formulas, https://www.tubeformsolutions.com/tube-bending-formulas";

    internal static MethodCard SheetSelection { get; } = new(
        "sheet.single.selection", Version, "Выбор метода одного гиба", SheetInputs + " Только K, BA или BD.",
        "Диагностика выбора.", SheetGeometryFormula, SheetScope, SheetSource, Verification, SheetExample);

    public static MethodCard SheetK { get; } = new(
        "sheet.single.k", Version, "Один гиб по K-фактору", SheetInputs + " K — доля толщины (1).",
        SheetOutputs, "BA = |θ|·(Ri+K·t); BD = 2·OSSB−BA; " + SheetGeometryFormula,
        SheetScope + " Постоянный K ∈ [0; 1].", SheetSource, Verification, SheetExample);

    public static MethodCard SheetBA { get; } = new(
        "sheet.single.ba", Version, "Один гиб по длине зоны гиба", SheetInputs + " Профиль задаёт BA (мм).",
        SheetOutputs, "BD = 2·OSSB−BA; " + SheetGeometryFormula,
        SheetScope + " Без подстановки K.", SheetSource, Verification, SheetExample);

    public static MethodCard SheetBD { get; } = new(
        "sheet.single.bd", Version, "Один гиб по вычету", SheetInputs + " Профиль задаёт BD (мм).",
        SheetOutputs, "BA = 2·OSSB−BD; " + SheetGeometryFormula,
        SheetScope + " Без подстановки K.", SheetSource, Verification, SheetExample);

    public static MethodCard SheetInverse { get; } = new(
        "sheet.single.inverse", Version, "Калибровка по одному образцу",
        SheetInputs + " Измеренная длина L и возможная погрешность δL (мм).",
        "OSSB, BDэфф, BAэфф (мм); Kэфф, |δK| (1); чувствительность (1/мм).",
        "OSSB = (Ri+t)·tan(|θ|/2); BDэфф = A+B−L; BAэфф = 2·OSSB−BDэфф; " +
        "Kэфф = (BAэфф/|θ|−Ri)/t; |δK| = |δL|/(t·|θ|).",
        "Один образец без припусков; t > 0, Ri ≥ 0, 0 < |θ| < π, A и B ≥ OSSB, BAэфф > 0. " +
        "Kэфф вне [0; 1] — диагностическое наблюдение. При малом угле чувствительность к ошибке длины возрастает. " +
        "Погрешности остальных размеров не учтены. Не утверждает профиль.",
        "Алгебраическое обращение модели K (§11.3 BendCalc). " + SheetSource, Verification,
        "ADR-0001 G0: при L=96 мм Kэфф=4/π−1. G2: 58/84; Ri=2,7; t=1,8 мм; θ=2π/5; L=139,6 мм → Kэфф≈0,329787913517.");

    public static MethodCard TubeGeometry { get; } = new(
        "tube.round.outer-strip", Version, "Геометрическая оценка наружной стенки круглой трубы",
        "D — номинальный наружный диаметр, t — толщина стенки, R — осевой радиус гиба (мм).",
        "R/D, D/t (1); удлинение внешней образующей и утонение (%); толщина наружной стенки (мм).",
        "u = D/(2·R); ε = 100·u; tнар = t/(1+u); утонение = 100·u/(1+u).",
        "Только круглая труба при D > 2t > 0 и R > D/2. Модель сохраняет объём и поперечную ширину полоски. " +
        "Не учитывает смещение нейтрального слоя и не прогнозирует овальность или допустимость гибки.",
        TubeSource, Verification, "ADR-0001 G2: D=38,1; t=1,65; R=76,2 мм → R/D=2; D/t≈23,09; 25%; 1,32 мм; 20%.");

    public static MethodCard Ovality { get; } = new(
        "tube.round.measured-ovality", Version, "Овальность по измеренным диаметрам",
        "D — номинальный наружный диаметр; Dmax, Dmin — фактические наружные диаметры одного сечения (мм).",
        "Овальность от номинального D (%).", "O = 100·(Dmax−Dmin)/D.",
        "D > 0, Dmax ≥ Dmin > 0. Одна станция измерения круглой трубы. Это обработка замеров, не прогноз.",
        TubeSource, Verification, "ADR-0001 G2: D=38,1; Dmax=38,7; Dmin=37,6 мм → O≈2,887139107612%.");

    public static MethodCard Springback { get; } = new(
        "springback.matched-turns", Version, "Пружинение по парным замерам",
        "Заданный свободный поворот q и пары свободный qi → нагруженный pi (рад); версия и область профиля.",
        "Нагруженный поворот p, компенсация p−q (рад); точный замер или соседние точки интерполяции.",
        "Точный узел p=pi. Только по явному правилу BendCalc: p = p1+(p2−p1)·(q−q1)/(q2−q1); Δ = p−q.",
        "Строго монотонные пары одной установки и одного направления при 0 < |угол| < π. " +
        "Повороты, не углы между полками. Без переноса на зеркальный гиб и без экстраполяции.",
        "Bend-Tech: Die Calibration and Springback Library Guide, https://www.bend-tech.com/files/die_calibration_and_springback_library_guide.pdf " +
        "(парные измерения; линейная интерполяция — правило BendCalc, не алгоритм производителя).",
        Verification, "ADR-0001 G2: 35→36°, 60→62,2°, 90→93,4°; 75→77,8°, Δ=+2,8°. Для 95° оценки нет.");

    public static ImmutableArray<MethodCard> All { get; } =
        [SheetK, SheetBA, SheetBD, SheetInverse, TubeGeometry, Ovality, Springback];
}
