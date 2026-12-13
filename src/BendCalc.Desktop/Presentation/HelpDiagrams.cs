using System.Globalization;
using System.Text;
using BendCalc.Geometry;

namespace BendCalc.Desktop.Presentation;

// Fixed 640 × 260 viewBox. The host scales the whole plate (including centred labels)
// uniformly. Geometry strings are invariant, while the captions and readings are Russian.
public sealed record HelpDiagram(string Caption, string Alt, IReadOnlyList<HelpStroke> Strokes,
    IReadOnlyList<HelpLabel> Labels);
public sealed record HelpStroke(string Data, string Color, double Width = 1.5, string? Fill = null, bool Dashed = false);
public sealed record HelpLabel(double X, double Y, string Text, string Color, double Size = 16, bool Strong = false);

public static class HelpDiagrams
{
    private const string Ink = "#183952", Axis = "#006B62", Bend = "#A4490A", Guide = "#49637B";
    private const string Metal = "#DBEFEC", Zone = "#FFE6C2", Pale = "#E9F0F5", Paper = "#FFFFFF";

    public static HelpDiagram? For(HelpPage page) => page.Id switch
    {
        "start" or "tutorial" or "geometry" or "GEO-T03" => Bracket(),
        "bases" or "BC-003" or "BC-004" => Radii(),
        "BC-005" => ShortBridge(),
        "chain" => Bracket(partial: true),
        "section" or "BC-002" => CrossSection(),
        "coordinates" => Symmetry(),
        "templates" => OverrideHeight(),
        "blank" or "allowances" or "blank.additive" => Allowances(),
        "cut" or "CUT_TRIM" or "CUT_RULE" or "CUT_KERF" => Cut(),
        "sheet" or "methods" or "sheet.strip.parallel" or "sheet.single.selection"
            or "sheet.single.k" or "sheet.single.ba" or "sheet.single.bd" => Sheet(page.Id),
        "profiles" or "sheet.single.inverse" => Sheet(page.Id),
        "springback" or "springback.matched-turns" => Springback(),
        "technology" or "sheet.hole.flat.zone" or "sheet.hole.outside.90" => Holes(),
        "winding" or "winding.archimedean" => Spiral(),
        "winding.ring" or "winding.arc" => CircleAndArc(),
        "winding.cylindrical" => Helix(),
        "spatial" => TubePath(),
        "dxf" => Dxf(),
        _ => TemplateCatalog.All.FirstOrDefault(t => t.Id == page.Id) is { } t ? Catalog(t) : null
    };

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Value(double v) => v.ToString("0.####", CultureInfo.GetCultureInfo("ru-RU"));
    private static string P(double x, double y) => $"{F(x)},{F(y)}";
    private static string P(Point2 p) => P(p.X, p.Y);

    private sealed class Plate
    {
        private readonly List<HelpStroke> strokes = [];
        private readonly List<HelpLabel> labels = [];

        internal HelpDiagram Finish(string caption, string alt) => new(caption, alt,
            strokes.AsReadOnly(), labels.AsReadOnly());

        internal void Path(string data, string color = Ink, double width = 1.5, string? fill = null, bool dash = false)
            => strokes.Add(new(data, color, width, fill, dash));

        internal void Text(double x, double y, string text, string color = Ink, double size = 16, bool strong = false)
            => labels.Add(new(x, y, text, color, size, strong));

        internal void Line(double x, double y, double u, double v, string color = Guide,
            double width = 1.3, bool dash = false) => Path($"M{P(x, y)} L{P(u, v)}", color, width, dash: dash);

        internal void Rect(double x, double y, double w, double h, string fill, string stroke = Ink, double width = 1.5)
            => Path($"M{P(x, y)} L{P(x + w, y)} L{P(x + w, y + h)} L{P(x, y + h)} Z", stroke, width, fill);

        internal void Circle(double x, double y, double r, string fill = Paper, string color = Axis, double width = 2)
            => Path($"M{P(x - r, y)} A{P(r, r)} 0 1 1 {P(x + r, y)} A{P(r, r)} 0 1 1 {P(x - r, y)} Z", color, width, fill);

        internal void Dot(double x, double y, string color = Axis) => Circle(x, y, 3.5, color, Paper, 1);

        // Dimension arrows point at the witness lines. Vertical text is never rotated.
        internal void Horizontal(double left, double right, double y, string label, string color = Guide)
        {
            Line(left, y, right, y, color);
            Path($"M{P(left, y)} L{P(left + 7, y - 3)} L{P(left + 7, y + 3)} Z " +
                 $"M{P(right, y)} L{P(right - 7, y - 3)} L{P(right - 7, y + 3)} Z", color, 1, color);
            Text((left + right) / 2, y - 16, label, color, 16, true);
        }

        internal void Vertical(double x, double top, double bottom, string label)
        {
            double mid = (top + bottom) / 2;
            Line(x, top, x, mid - 15);
            Line(x, mid + 15, x, bottom);
            Path($"M{P(x, top)} L{P(x - 3, top + 7)} L{P(x + 3, top + 7)} Z " +
                 $"M{P(x, bottom)} L{P(x - 3, bottom - 7)} L{P(x + 3, bottom - 7)} Z", Guide, 1, Guide);
            Text(x, mid, label, Guide, 16, true);
        }
    }

    // Only the immutable built-in examples are used here. The current job is never read or modified.
    private static GeometryModel? Example(TemplateInfo template)
    {
        var layout = template.Layouts[0];
        return new GeometryBuilder().Build(new TemplateRequest(template.Id, template.Defaults, Section.Round(6),
            layout.Basis, layout.Variant, template.Version)).Model;
    }

    private static GeometryModel? TeachingExample() =>
        Example(TemplateCatalog.All.Single(t => t.Id == "GEO-T03"));

    // Project the analytic arcs, not a low-resolution preview polyline. Flipping Y reverses the SVG/WPF sweep.
    private sealed class View(GeometryModel model, double x, double y, double width, double height)
    {
        private readonly double scale = Math.Min(width / model.MaterialBounds.Width, height / model.MaterialBounds.Height);

        internal Point2 Map(Point2 p)
        {
            var b = model.MaterialBounds;
            return new(x + width / 2 + (p.X - (b.MinX + b.MaxX) / 2) * scale,
                y + height / 2 - (p.Y - (b.MinY + b.MaxY) / 2) * scale);
        }

        private string Edge(Segment s, bool reverse = false)
        {
            string end = P(Map(reverse ? s.Start : s.End));
            if (s.Radius is not { } r) return " L" + end;
            int large = Math.Abs(s.SweepRadians) > Math.PI ? 1 : 0;
            int sweep = (s.SweepRadians < 0) != reverse ? 1 : 0;
            return $" A{P(r * scale, r * scale)} 0 {large} {sweep} {end}";
        }

        internal void Contour(Plate plate)
        {
            var path = new StringBuilder("M" + P(Map(model.LeftBoundary[0].Start)));
            foreach (var s in model.LeftBoundary) path.Append(Edge(s));
            path.Append(Edge(model.EndCaps[1]));
            foreach (var s in model.RightBoundary.Reverse()) path.Append(Edge(s, reverse: true));
            plate.Path(path.Append(" Z").ToString(), Ink, 1.6, Metal);
        }

        internal void Centerline(Plate plate, bool omitFirst = false, bool contacts = true, bool singleColor = false)
        {
            foreach (var s in model.Segments)
            {
                bool omitted = omitFirst && s == model.Segments[0];
                var tone = omitted ? Guide : s.IsArc && !singleColor ? Bend : Axis;
                plate.Path("M" + P(Map(s.Start)) + Edge(s), tone, omitted ? 2 : 3.25, dash: omitted);
            }
            if (!contacts) return;
            foreach (var s in model.Segments.Skip(1))
            {
                var p = Map(s.Start);
                plate.Dot(p.X, p.Y, Ink);
            }
        }
    }

    private static HelpDiagram? Catalog(TemplateInfo template)
    {
        if (Example(template) is not { } model) return null;
        var d = new Plate();
        var view = new View(model, 48, 48, 286, 162);
        view.Contour(d);
        view.Centerline(d);
        var origin = view.Map(model.Segments[0].Start);
        d.Circle(origin.X, origin.Y, 4.5, Paper, Axis, 2.5);
        foreach (var s in model.Segments.Where(s => !s.IsArc))
        {
            var mid = view.Map((s.Start + s.End) * .5);
            var shift = s.Label switch
            {
                "H1" => new Point2(-34, 0),
                "H2" => new Point2(34, 0),
                "A" when template.Id == "GEO-T07" => new Point2(-25, 0),
                "C" when template.Id == "GEO-T07" => new Point2(25, 0),
                "B" when template.Id == "GEO-T02" => new Point2(34, 4),
                "B" when template.Id == "GEO-T05" => new Point2(-27, -6),
                "B" => new Point2(0, 28),
                "A" when template.Id != "GEO-T06" => new Point2(0, 28),
                _ => new Point2(0, -27)
            };
            d.Text(mid.X + shift.X, mid.Y + shift.Y, s.Label!, Axis, 17, true);
        }
        if (model.Segments.Count == 1 && model.Segments[0].Center is { } center)
        {
            var c = view.Map(center);
            double r = c.X - origin.X;
            double v = c.Y - origin.Y;
            d.Line(c.X, c.Y, origin.X, origin.Y);
            d.Dot(c.X, c.Y, Ink);
            d.Text(c.X - r / 2 + (r == 0 ? 19 : 0), c.Y - v / 2 - (v == 0 ? 17 : 0), "R", Guide, 17, true);
            if (template.Id == "GEO-T09")
            {
                var end = view.Map(model.Segments[0].End);
                d.Line(origin.X, origin.Y, end.X, end.Y, Guide, 1.4, true);
            }
        }
        d.Line(378, 21, 378, 239, Pale, 2);
        d.Text(506, 32, "Пруток Ø6 мм", Ink, 18, true);
        var values = template.Defaults.Select(item =>
        {
            bool degree = template.Layouts[0].Fields.Single(f => f.Keys.Contains(item.Key)).Unit == "deg";
            string key = item.Key.Replace("alpha", "α", StringComparison.Ordinal).Replace("phi", "φ", StringComparison.Ordinal);
            return key + " = " + Value(item.Value) + (degree ? "°" : "");
        }).ToArray();
        int rows = (values.Length + 1) / 2;
        for (int i = 0; i < values.Length; i++)
        {
            bool centered = i == values.Length - 1 && i % 2 == 0;
            d.Text(centered ? 506 : i % 2 == 0 ? 448 : 565, 127 + 30 * (i / 2 - (rows - 1) / 2d), values[i]);
        }
        string length = $"L {(model.ArcLength == 0 ? "=" : "≈")} {Value(model.Length)} мм";
        d.Text(506, 226, length, Axis, 19, true);
        string caption = template.Id switch
        {
            "GEO-T01" => "Размер L измеряют между плоскими торцами.",
            "GEO-T02" => "Поворот 60° соответствует внутреннему углу 120°.",
            "GEO-T04" => "Длины ножек и радиусы слева и справа различаются.",
            "GEO-T05" => "Два равных встречных поворота дают параллельные полки.",
            "GEO-T06" => "Радиусы R1…R4 отсчитывают от левого торца по ходу оси.",
            "GEO-T07" => "Длины A и C задают отдельно, без полукруга между ними.",
            "GEO-T08" => "В варианте «Только дуга» прямых участков нет.",
            "GEO-T09" => "В длину входит дуга 270°, а не хорда между торцами.",
            "GEO-T10" => "Длины H1 и H2 измеряют вдоль наклонных ножек.",
            _ => "Кружок отмечает начало оси, точки обозначают касания."
        };
        return d.Finish(caption, $"{template.Name}. Пруток Ø6 мм. Размеры в мм, углы в градусах: " +
            string.Join("; ", values) + ". " + length + ".");
    }

    private static HelpDiagram? Bracket(bool partial = false)
    {
        if (TeachingExample() is not { } model) return null;
        var d = new Plate();
        var view = new View(model, 99, 26, 294, 177);
        view.Contour(d);
        view.Centerline(d, omitFirst: partial);
        var first = model.Segments[0];
        var bridge = model.Segments[2];
        var a = view.Map(first.Start);
        var b = view.Map(first.End);
        var c = view.Map(bridge.Start);
        var e = view.Map(bridge.End);
        d.Line(43, a.Y, a.X - 13, a.Y);
        d.Line(43, b.Y, b.X - 13, b.Y);
        d.Vertical(52, a.Y, b.Y, $"H = {Value(first.Length)}");
        d.Line(c.X, c.Y + 13, c.X, 244);
        d.Line(e.X, e.Y + 13, e.X, 244);
        d.Horizontal(c.X, e.X, 237, $"B = {Value(bridge.Length)}");
        if (partial)
        {
            d.Text(247, 63, "Без первой ножки", Guide, 17, true);
            d.Path("M206,85 L165,115 L112,115", Guide);
            d.Dot(108, 115, Guide);
            d.Text(515, 42, "Вся ось, мм", Guide);
            d.Text(515, 73, Value(model.Length), Ink, 22, true);
            d.Text(515, 119, "− 50 мм", Bend, 19, true);
            d.Line(434, 143, 596, 143);
            d.Text(515, 173, "В сумме, мм", Guide);
            d.Text(515, 205, Value(model.Length - first.Length), Axis, 22, true);
            return d.Finish("Пунктирное звено остаётся в чертеже, но не входит в сумму.",
                "Пять звеньев скобы: 50, дуга 90°, 80, дуга 90°, 50 мм. Без первой ножки 148,8496 мм вместо 198,8496 мм.");
        }
        d.Text(246, 66, "Пруток Ø6 мм", Ink, 18, true);
        d.Text(246, 126, "Две дуги по 90°", Bend, 17, true);
        d.Path("M196,143 L145,170 L113.27,188.73 M296,143 L347,170 L378.73,188.73", Bend);
        d.Text(515, 43, "Rвн = 3 мм", Ink, 18);
        d.Text(515, 75, "Rоси = 6 мм", Bend, 18, true);
        d.Line(423, 108, 607, 108, Pale, 2);
        d.Text(515, 143, "L = 180 + 6π", Guide, 18);
        d.Text(515, 185, Value(model.Length) + " мм", Axis, 21, true);
        return d.Finish("Размеры H и B не включают дуги. Точки показывают касания.",
            "Скоба Ø6 мм: две ножки по 50 и перемычка 80 мм. При внутреннем радиусе 3 мм радиус оси 6 мм. " +
            "Три прямые дают 180 мм, две четверти окружности добавляют 6π мм. Всего 198,8496 мм.");
    }

    private static HelpDiagram Radii()
    {
        var d = new Plate();
        d.Path("M55,22 L55,53 A150,150 0 0 0 205,203 L294,203 L294,103 L205,103 A50,50 0 0 1 155,53 L155,22 Z",
            Ink, 2, Metal);
        d.Path("M105,22 L105,53 A100,100 0 0 0 205,153 L294,153", Axis, 3, dash: true);
        d.Path("M193,53 L217,53 M205,41 L205,65", Guide);
        d.Text(256, 53, "Центр", Guide);
        d.Line(205, 53, 205, 203, Guide, 1.3, true);
        d.Text(467, 42, "Сечение Ø6 мм", Ink, 19, true);
        foreach (var (y, title, color) in new[]
        {
            (103, "Внутренний R = 3 мм", Ink),
            (153, "Осевой R = 6 мм", Axis),
            (203, "Наружный R = 9 мм", Ink)
        })
        {
            d.Line(205, y, 340, y, color);
            d.Dot(205, y, color);
            d.Text(474, y, title, color, 17, true);
        }
        return d.Finish("К внутреннему радиусу прибавьте половину диаметра прутка.",
            "Три дуги имеют общий центр. От него до внутренней поверхности 3 мм, до оси 6 мм, до наружной поверхности 9 мм.");
    }

    private static HelpDiagram? ShortBridge()
    {
        if (TeachingExample() is not { } model) return null;
        var d = new Plate();
        // The left limit is an illustration of a rejected input, not a valid GEO-T03.
        d.Path("M78,65 L78,107 A90,90 0 0 0 258,107 L258,65 L198,65 L198,107 A30,30 0 0 1 138,107 L138,65 Z",
            Ink, 1.6, Zone);
        d.Path("M108,65 L108,107 A60,60 0 0 0 228,107 L228,65", Bend, 3);
        d.Dot(168, 167, Bend);
        d.Line(78, 66, 78, 31);
        d.Line(258, 66, 258, 31);
        d.Horizontal(78, 258, 38, "W = 18 мм", Bend);
        d.Text(168, 229, "B = 0 мм", Bend, 18, true);
        var view = new View(model, 337, 56, 264.6, 159.3);
        view.Contour(d);
        view.Centerline(d);
        d.Line(337, 56, 337, 31);
        d.Line(601.6, 56, 601.6, 31);
        d.Horizontal(337, 601.6, 38, "W = 98 мм");
        d.Text(469, 135, "B = 80 мм", Axis, 18, true);
        d.Line(469, 154, 469, 207, Axis);
        d.Dot(469, 207, Axis);
        d.Line(301, 26, 301, 235, Pale, 2);
        return d.Finish("При Ø6 и Rвн = 3 мм для прямой перемычки нужно W > 18 мм.",
            "Слева предельный случай без перемычки: наружные радиусы 9 + 9 мм занимают всю ширину. " +
            "Справа учебная скоба с прямой 80 мм. Масштабы рисунков разные.");
    }

    private static HelpDiagram CrossSection()
    {
        var d = new Plate();
        d.Circle(171, 110, 92, Metal, Ink);
        d.Circle(171, 110, 73.6, Paper, Ink);
        d.Path("M171,10 L171,207 M61,110 L282,110", Guide, 1.2, dash: true);
        d.Line(79, 110, 79, 244);
        d.Line(263, 110, 263, 244);
        d.Horizontal(79, 263, 239, "Ø20 мм");
        d.Path("M235,58 L274,41 L327,41", Axis, 1.8);
        d.Dot(235, 58);
        d.Text(453, 41, "Стенка t = 2 мм", Axis, 19, true);
        d.Line(244.6, 110, 327, 110, Guide);
        d.Dot(244.6, 110, Guide);
        d.Text(465, 110, "Внутри Ø16 мм", Ink, 19, true);
        d.Text(465, 196, "20 − 2 × 2 = 16 мм", Guide, 18);
        return d.Finish("Для трубы укажите наружный диаметр и толщину одной стенки.",
            "Кольцевое сечение трубы. При наружном диаметре 20 мм стенку 2 мм вычитают с обеих сторон. Отверстие 16 мм.");
    }

    private static HelpDiagram? Symmetry()
    {
        if (TeachingExample() is not { } model) return null;
        var d = new Plate();
        var view = new View(model, 173, 47, 294, 177);
        d.Line(320, 14, 320, 226, Guide, 1.4, true);
        d.Path("M182,179 L182,215 L218,215", Guide, 1.3, dash: true);
        d.Path("M182,47 L182,197 A18,18 0 0 0 200,215 L320,215", Axis, 4);
        d.Path("M320,215 L440,215 A18,18 0 0 0 458,197 L458,47", Guide, 3, dash: true);
        foreach (var p in new Point2[] { new(0, 0), new(92, 0), new(0, -56), new(46, -56) })
        {
            var v = view.Map(p);
            d.Dot(v.X, v.Y, p == new Point2(0, -56) ? Bend : Axis);
        }
        d.Text(182, 24, "(0; 0)", Axis, 17, true);
        d.Text(458, 24, "(92; 0)", Guide, 17, true);
        d.Text(242, 94, "X = 46", Guide, 17, true);
        d.Line(281, 94, 320, 94);
        d.Text(559, 112, "Зеркало", Guide);
        d.Line(463, 112, 517, 112);
        d.Text(246, 169, "R = 6", Bend, 16, true);
        d.Path("M222,178 L187.27,209.73", Bend);
        d.Text(86, 193, "Вершина", Bend, 16, true);
        d.Text(86, 221, "(0; −56)", Bend, 17);
        d.Line(131, 215, 178, 215, Bend);
        d.Text(320, 239, "(46; −56)", Axis, 17, true);
        return d.Finish("Ось зеркала проходит через X = 46 мм. Вершина не лежит на дуге.",
            "Половина скобы идёт от (0; 0) через скругление R6 у виртуальной вершины (0; −56) до (46; −56). " +
            "Отражённая часть заканчивается в (92; 0). Координаты в мм.");
    }

    private static HelpDiagram? OverrideHeight()
    {
        var d = new Plate();
        // At fixed R = 6 the virtual vertex is 6 mm below the tangent. Show both versions at one scale.
        var example = TemplateCatalog.All.Single(t => t.Id == "GEO-T03");
        foreach (var (x, depth, color) in new[] { (160, 56, Guide), (480, 60, Axis) })
        {
            var dimensions = new Dictionary<string, double>(example.Defaults) { ["H"] = depth - 6 };
            if (Example(example with { Defaults = dimensions }) is not { } model) return null;
            var view = new View(model, x - 122.5, 49, 245, model.MaterialBounds.Height * 2.5);
            view.Contour(d);
            view.Centerline(d);
            d.Text(x, 24, $"Y = −{Value(depth)} мм", color, 18, true);
            d.Text(x, 102, $"Прямая {Value(depth - 6)}", color, 17, true);
            d.Line(x - 65, 102, x - 115, 102, color);
            d.Text(x, 149, "B = 80", Guide, 16);
            d.Text(x, 235, $"L ≈ {Value(model.Length)} мм", color, 18, true);
        }
        d.Line(320, 21, 320, 239, Pale, 2);
        return d.Finish("Изменение Y с −56 до −60 мм удлиняет каждую ножку на 4 мм.",
            "При радиусе оси 6 мм длина прямой ножки увеличивается с 50 до 54 мм, перемычка остаётся 80 мм. " +
            "Общая длина увеличивается с 198,8496 до 206,8496 мм.");
    }

    private static HelpDiagram Allowances()
    {
        var d = new Plate();
        const double scale = 2.7, extra = 1.5 * scale;
        double length = 180 + 6 * Math.PI, w = scale * length;
        double left = 320 - w / 2, right = 320 + w / 2;
        d.Rect(left, 101, w, 49, Metal);
        d.Rect(left - extra, 101, extra, 49, Zone, Bend);
        d.Rect(right, 101, extra, 49, Zone, Bend);
        d.Path($"M{P(left - extra / 2, 108)} L88,56 L140,56 M{P(right + extra / 2, 108)} L552,56 L500,56", Bend, 1.6);
        d.Text(138, 34, "+1,5 мм", Bend, 18, true);
        d.Text(502, 34, "+1,5 мм", Bend, 18, true);
        d.Text(320, 125, $"По оси {Value(length)} мм", Axis, 19, true);
        d.Line(left - extra, 158, left - extra, 221);
        d.Line(right + extra, 158, right + extra, 221);
        d.Horizontal(left - extra, right + extra, 213, $"Заготовка {Value(length + 3)} мм", Ink);
        return d.Finish("По 1,5 мм на торец: к заготовке добавится 3 мм, ось не изменится.",
            "На концах заготовки показаны два припуска на торцовку. Длина по оси 198,8496 мм. С припусками 201,8496 мм.");
    }

    private static HelpDiagram Cut()
    {
        // CUT-2, stock R. Each real separation consumes kerf, including the one before the reusable tail.
        var d = new Plate();
        const double x = 39.5, k = 4.25;
        void Part(double start, double length, string fill, string edge = Ink) =>
            d.Rect(x + k * start, 92, k * length, 54, fill, edge, 1.3);
        Part(0, 1, Pale);
        Part(1, 60, Metal);
        Part(61, 2, Zone, Bend);
        Part(63, 35, Metal);
        Part(98, 2, Zone, Bend);
        Part(100, 31, Pale);
        Part(131, 1, Pale);
        d.Text(171, 119, "60 мм", Axis, 18, true);
        d.Text(381.6, 119, "35 мм", Axis, 18, true);
        d.Text(530.4, 119, "Возврат 31", Ink, 16, true);
        d.Path("M303,98 L303,57 L460.25,57 L460.25,98", Bend, 1.8);
        d.Text(381.6, 33, "Два пропила по 2 мм", Bend, 17, true);
        d.Path("M41.625,140 L69,173 L212,173 M598.375,140 L571,173 L428,173", Guide);
        d.Text(320, 173, "Торцовки по 1 мм", Guide, 17);
        d.Path("M39.5,153 L39.5,243 M600.5,153 L600.5,243", Guide);
        d.Horizontal(39.5, 600.5, 236, "Хлыст R · 132 мм", Ink);
        return d.Finish("Две заготовки занимают 95 мм. После резов остаётся 31 мм.",
            "Пример CUT-2: 132 = 1 + 60 + 2 + 35 + 2 + 31 + 1 мм. Хвост длиннее порога 20 мм и пригоден для возврата.");
    }

    private static HelpDiagram Sheet(string id)
    {
        bool measured = id is "profiles" or "sheet.single.inverse";
        var d = new Plate();
        // At 3 DIP/mm: outside radius 4, inside 2, tangents offset by 4 mm at each leg.
        d.Path("M80,63 L80,171 A12,12 0 0 0 92,183 L260,183 L260,177 L92,177 A6,6 0 0 1 86,171 L86,63 Z",
            Ink, 1.7, Metal);
        d.Path("M80,171 A12,12 0 0 0 92,183 L92,177 A6,6 0 0 1 86,171 Z", Bend, 1.2, Zone);
        d.Path("M80,172 L80,183 L91,183", Guide, 1.2, dash: true);
        d.Line(36, 63, 76, 63);
        d.Line(36, 183, 76, 183);
        d.Vertical(44, 63, 183, "A = 40");
        d.Path("M80,189 L80,238 M260,189 L260,238", Guide);
        d.Horizontal(80, 260, 231, "B = 60");
        d.Text(170, 30, "Наружные полки", Ink, 18, true);
        d.Text(179, 88, "t = Rвн = 2 мм", Guide);
        string method = id switch
        {
            "sheet.single.bd" => "BD ≈ 3,6018",
            "sheet.single.ba" => "Гиб 90°",
            _ => measured ? "K ≈ 0,27324" : "K = 0,4"
        };
        d.Text(180, 124, method, Axis, 18, true);
        d.Path(measured ? "M302,132 L272,132 M282,122 L272,132 L282,142" :
            "M272,132 L302,132 M292,122 L302,132 L292,142", Axis, 2.5);
        double ba = measured ? 4 : 1.4 * Math.PI;
        double length = 36 + ba + 56, end = 325 + 3 * length;
        double startZone = 325 + 36 * 3, zoneWidth = 3 * ba, midZone = startZone + zoneWidth / 2;
        d.Rect(325, 88, 3 * length, 90, Metal);
        d.Rect(startZone, 88, zoneWidth, 90, Zone, Bend);
        d.Line(midZone, 77, midZone, 188, Bend, 1.6, true);
        d.Text(379, 133, "36", Axis, 18, true);
        d.Text(end - 84, 133, "56", Axis, 18, true);
        d.Text(473, 30, measured ? "Замер до гиба" : "Полоса 30 мм", Ink, 18, true);
        d.Text(473, 61, $"BA {(measured ? "=" : "≈")} {Value(ba)} мм", Bend, 17, true);
        d.Line(325, 184, 325, 238);
        d.Line(end, 184, end, 238);
        d.Horizontal(325, end, 231, $"L {(measured ? "=" : "≈")} {Value(length)} мм", Axis);
        return measured
            ? d.Finish("От измеренной длины без припусков вычтите обе прямые.",
                "Образец 96 мм: 36 и 56 мм заняли прямые. Остаток 4 мм даёт BA, а при повороте 90° получаем K ≈ 0,27324.")
            : d.Finish(id == "sheet.single.bd" ? "Из суммы наружных полок вычитают BD. Повторно BA не прибавляют." :
                "Зона BA лежит между прямыми. Линия BEND идёт посередине.",
                "Гиб 90°, наружные размеры 40 и 60 мм. На развёртке: прямая 36, зона гиба 4,3982 и прямая 56 мм. " +
                "Длина 96,3982 мм. При расчёте через вычет BD не прибавляйте BA повторно.");
    }

    private static HelpDiagram Holes()
    {
        var d = new Plate();
        d.Text(159, 24, "Наружная база", Ink, 18, true);
        d.Text(478, 24, "Ось зоны гиба", Ink, 18, true);
        d.Line(320, 18, 320, 240, Pale, 2);
        // Both examples use 14 DIP/mm. The distances refer to different datums.
        d.Rect(30, 90, 245, 101, Metal);
        d.Line(275, 52, 275, 242, Bend, 2.7);
        d.Circle(128, 140, 35, Paper, Ink);
        d.Line(85, 140, 171, 140, Guide, 1.2, true);
        d.Line(128, 58, 128, 184, Guide, 1.2, true);
        d.Horizontal(128, 275, 66, "C = 10,5");
        d.Text(61, 116, "Ø5", Ink, 16, true);
        d.Line(79, 119, 97, 124);
        d.Line(163, 140, 163, 244);
        d.Horizontal(163, 275, 237, "e = 8", Axis);
        d.Rect(343, 90, 272, 101, Metal);
        d.Rect(535, 90, 56, 101, Zone, Bend);
        d.Line(563, 56, 563, 200, Bend, 1.8, true);
        d.Circle(423, 140, 42, Paper, Ink);
        d.Line(373, 140, 473, 140, Guide, 1.2, true);
        d.Line(423, 58, 423, 190, Guide, 1.2, true);
        d.Horizontal(423, 563, 66, "C = 10");
        d.Text(364, 108, "Ø6", Ink, 16, true);
        d.Line(377, 112, 388, 117);
        d.Line(465, 140, 465, 244);
        d.Line(535, 191, 535, 244);
        d.Horizontal(465, 535, 237, "g = 5", Axis);
        d.Text(584, 221, "BA = 4", Bend, 16, true);
        return d.Finish("Слева e измеряют до наружной базы, справа g до края зоны BA.",
            "Размеры в мм. Слева от 10,5 вычитают радиус отверстия 2,5. Справа от 10 вычитают радиус 3 и половину BA, равную 2.");
    }

    private static HelpDiagram Springback()
    {
        var d = new Plate();
        // Plot the two adjacent calibration nodes, not an extrapolated fit through all samples.
        d.Text(191, 25, "Под нагрузкой, °", Ink, 17, true);
        d.Path("M82,49 L82,200 L363,200", Guide);
        d.Path("M98,187 L347.6,62.2", Axis, 3);
        d.Line(82, 124.6, 222.8, 124.6, Bend, 1.5, true);
        d.Line(222.8, 124.6, 222.8, 200, Bend, 1.5, true);
        foreach (var (x, y, q, p, color) in new[] {
            (98d, 187d, "60", "62,2", Axis), (222.8, 124.6, "75", "77,8", Bend), (347.6, 62.2, "90", "93,4", Axis) })
        {
            d.Circle(x, y, 4, color, color);
            d.Text(43, y, p, color, 16, true);
            d.Text(x, 218, q, color, 16, true);
        }
        d.Text(220, 243, "После разгрузки, °", Ink, 16);
        d.Text(502, 69, "Требуется 75°", Guide, 18);
        d.Text(502, 116, "Поворот 77,8°", Bend, 19, true);
        d.Text(502, 159, "Поправка +2,8°", Ink, 18, true);
        return d.Finish("Для 75° берут два соседних замера той же установки: 60° и 90°.",
            "После разгрузки 60° соответствуют 62,2° под нагрузкой, 90° соответствуют 93,4°. В середине интервала получаем 77,8°.");
    }

    private static HelpDiagram CircleAndArc()
    {
        var d = new Plate();
        d.Text(167, 25, "Замкнутое кольцо", Ink, 18, true);
        d.Text(476, 25, "Открытая дуга", Ink, 18, true);
        d.Circle(167, 130, 74, Paper, Axis, 4);
        d.Path("M402,130 A74,74 0 0 0 550,130", Bend, 4);
        d.Dot(402, 130, Bend);
        d.Dot(550, 130, Bend);
        d.Line(320, 24, 320, 236, Pale, 2);
        foreach (int x in new[] {167, 476})
        {
            d.Line(x, 130, x + 74, 130);
            d.Dot(x, 130, Ink);
            d.Text(x + 35, 113, "R10", Guide);
        }
        d.Text(167, 234, "2πR ≈ 62,8319 мм", Axis, 18, true);
        d.Text(476, 234, "πR ≈ 31,4159 мм", Bend, 18, true);
        return d.Finish("У кольца нет торцов. У открытой дуги два отдельных конца.",
            "Радиус оси 10 мм. Слева полный оборот 360°, справа полукруг 180°. Длины отличаются вдвое.");
    }

    // Sampled projections below are illustrative paths only, never a source of calculation or DXF data.
    private static string Trace(int steps, Func<double, Point2> at)
    {
        var path = new StringBuilder("M" + P(at(0)));
        for (int i = 1; i <= steps; i++) path.Append(" L").Append(P(at((double)i / steps)));
        return path.ToString();
    }

    private static HelpDiagram Spiral()
    {
        var d = new Plate();
        d.Path(Trace(256, t =>
        {
            double a = t * 4 * Math.PI, r = (20 + 12 * t) * 3.6;
            return new(159 + r * Math.Cos(a), 134 - r * Math.Sin(a));
        }), Axis, 3.2);
        d.Dot(159, 134, Ink);
        d.Line(159, 134, 274.2, 134);
        d.Text(194, 115, "20", Ink, 17, true);
        foreach (double x in new[] {231, 252.6, 274.2}) d.Dot(x, 134, Bend);
        d.Path("M252.6,133 L298,73 L331,73 M274.2,134 L298,150 L331,150", Bend, 1.5);
        d.Text(468, 36, "Спираль Архимеда", Ink, 19, true);
        d.Text(471, 73, "1 оборот · R = 26 мм", Guide, 17);
        d.Text(471, 111, "+6 мм за оборот", Bend, 18, true);
        d.Text(471, 150, "2 оборота · R = 32 мм", Guide, 17);
        d.Text(471, 207, "b = 3/π мм/рад", Axis, 19, true);
        return d.Finish("Шаг по радиусу за оборот делят на 2π, чтобы получить b.",
            "Спираль начинается на радиусе 20 мм. После первого оборота радиус 26 мм, после второго 32 мм. Все точки лежат в одной плоскости.");
    }

    private static HelpDiagram Helix()
    {
        var d = new Plate();
        d.Path("M151,15 L151,244", Guide, 1.2, dash: true);
        for (int half = 0; half < 5; half++)
        {
            bool front = half % 2 == 0;
            d.Path(Trace(60, t =>
            {
                double angle = (half + t) * Math.PI;
                return new(151 + 74 * Math.Cos(angle), 225 - (half + t) * 37.5 - 27 * Math.Sin(angle));
            }), front ? Axis : Guide, front ? 3.4 : 1.8, dash: !front);
        }
        d.Path("M225,225 L298,225 M225,150 L298,150", Guide);
        d.Vertical(267, 150, 225, "p = 15");
        d.Dot(225, 225, Bend);
        d.Dot(77, 37.5, Bend);
        d.Path("M74,37.5 L33,37.5 M225,225 L33,225", Guide, 1.2, dash: true);
        d.Vertical(40, 37.5, 225, "37,5");
        d.Text(461, 48, "2,5 витка", Ink, 19, true);
        d.Text(461, 95, "Осевой диаметр 20 мм", Axis, 18, true);
        d.Text(461, 141, "Подъём 37,5 мм", Guide, 17);
        d.Text(461, 193, "L ≈ 161,4938 мм", Ink, 19, true);
        return d.Finish("Шаг p измеряют вдоль оси цилиндра за один полный оборот.",
            "Цилиндрическая винтовая линия с осевым диаметром 20 мм и шагом 15 мм за 2,5 витка поднимается на 37,5 мм.");
    }

    private static HelpDiagram TubePath()
    {
        var d = new Plate();
        // Oblique projection of the tutorial coordinates. The second plane rotates about the common tangent +Y.
        static Point2 Project(double x, double y, double z) => new(43 + 7 * x + 4.5 * y, 211 - 2 * y - 6.6 * z);
        d.Path("M43,211 L253,211 L320.5,181 L110.5,181 Z", Axis, 1.3, Metal);
        d.Path("M298,191 L365.5,161 L365.5,29 L298,59 Z", Bend, 1.3, Zone);
        string first = Trace(40, t =>
        {
            double a = Math.PI / 2 * t;
            return Project(20 + 10 * Math.Sin(a), 10 - 10 * Math.Cos(a), 0);
        });
        string second = Trace(40, t =>
        {
            double a = Math.PI / 2 * t;
            return Project(30, 15 + 10 * Math.Sin(a), 10 - 10 * Math.Cos(a));
        });
        string lines = "M43,211 L183,211 M298,191 L320.5,181 M365.5,95 L365.5,29";
        foreach (var path in new[] { lines, first, second }) d.Path(path, Ink, 12);
        d.Path(lines, Paper, 6);
        d.Path(first, Axis, 6);
        d.Path(second, Bend, 6);
        d.Dot(43, 211, Ink);
        d.Dot(365.5, 29, Ink);
        d.Text(112, 239, "20", Ink, 17, true);
        d.Text(326, 217, "5", Ink, 17, true);
        d.Text(391, 64, "10", Ink, 17, true);
        d.Text(143, 118, "XY · β = 0°", Axis, 18, true);
        d.Path("M144,135 L180,161 L218,184", Axis, 1.6);
        d.Text(144, 47, "YZ · β = 90°", Bend, 18, true);
        d.Path("M215,47 L256,47 L313,85", Bend, 1.6);
        d.Text(514, 44, "Труба Ø6 × 1", Ink, 19, true);
        d.Text(514, 88, "Два гиба R10", Guide, 17);
        d.Text(514, 124, "α = 90°", Guide, 17);
        d.Text(514, 169, "Конец (30; 25; 20)", Ink, 17);
        d.Text(514, 212, "L ≈ 66,4159 мм", Axis, 19, true);
        return d.Finish("Угол α задаёт гиб, β разворачивает его плоскость вокруг касательной.",
            "Труба начинается в (0; 0; 0). Прямые 20, 5 и 10 мм разделены двумя гибами R10 по 90°. " +
            "Первый лежит в XY, второй в параллельной YZ плоскости при X = 30 мм.");
    }

    private static HelpDiagram? Dxf()
    {
        if (TeachingExample() is not { } model) return null;
        var d = new Plate();
        var view = new View(model, 35, 56, 245, 147.5);
        view.Contour(d);
        view.Centerline(d, contacts: false, singleColor: true);
        foreach (var s in model.Segments.Where(s => s.IsArc))
        {
            var c = view.Map(s.Center!.Value);
            d.Path($"M{P(view.Map(s.Start))} L{P(c)} L{P(view.Map(s.End))}", Bend, 1.8, dash: true);
        }
        d.Text(157, 24, "Деталь", Ink, 18, true);
        d.Text(157, 82, "AXIS", Axis, 17, true);
        d.Line(125, 82, 42.5, 82, Axis);
        d.Dot(42.5, 82);
        d.Text(157, 140, "AUX", Bend, 17, true);
        d.Path("M127,140 L91,140 L57.5,181", Bend, 1.5);
        d.Text(157, 236, "CONTOUR", Ink, 17, true);
        d.Line(157, 220, 157, 203.5);
        d.Line(320, 24, 320, 236, Pale, 2);
        d.Text(479, 24, "Развёртка", Ink, 18, true);
        d.Rect(353, 98, 255, 79, Metal);
        d.Rect(448, 98, 11.6, 79, Zone, Bend);
        d.Line(453.8, 87, 453.8, 186, Bend, 1.8, true);
        d.Text(454, 69, "BEND", Bend, 17, true);
        d.Text(483, 233, "FLAT", Ink, 17, true);
        d.Line(483, 218, 483, 177);
        return d.Finish("Выбирайте ось или одну границу. Линия гиба относится к развёртке.",
            "У детали на AXIS лежит ось, на CONTOUR границы и торцы, на AUX радиусы к точкам касания. " +
            "На развёртке контур полосы лежит на FLAT, положение гиба на BEND.");
    }
}
