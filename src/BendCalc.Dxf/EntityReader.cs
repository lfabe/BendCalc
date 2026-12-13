using BendCalc.Geometry;

namespace BendCalc.Dxf;

internal static class EntityReader
{
    private readonly record struct Vertex(Point2 Point, double Bulge);

    internal static (List<Edge> Edges, double Plane, bool Reflected) Read(Record r, string id, List<Record> vertices)
    {
        if (r.Kind is not ("LINE" or "ARC" or "CIRCLE" or "LWPOLYLINE" or "POLYLINE"))
            throw new DxfProblem($"Объект {r.Kind} не поддерживается.", r.Line);
        ValidateClass(r);
        if (r.Kind != "LWPOLYLINE" && r.Number(38, 0) != 0)
            throw new DxfProblem("Неоднозначная высота объекта (группа 38).", r.Line);
        if (r.Number(39, 0) != 0) throw new DxfProblem("Объект с ненулевой толщиной по Z.", r.Line);
        double zAxis = r.Number(230, 1);
        if (r.Number(210, 0) != 0 || r.Number(220, 0) != 0 || zAxis == 0)
            throw new DxfProblem("Поддерживается только плоскость с нормалью вдоль ±Z.", r.Line);
        int sign = Math.Sign(zAxis);
        if (r.Kind == "LINE")
        {
            // LINE endpoints are WCS points. An extrusion direction does not mirror them.
            double z = r.Number(30, 0);
            if (r.Number(31, 0) != z) throw new DxfProblem("Пространственная прямая.", r.Line);
            return ([Line(id, 0, new(r.Number(10), r.Number(20)), new(r.Number(11), r.Number(21)))], z, false);
        }

        // For normals ±Z, Autodesk's arbitrary-axis rule gives Ax = ±X and Ay = +Y.
        // This reverses the signed sweep exactly once for a reflected object plane.
        double plane = sign * r.Number(r.Kind == "LWPOLYLINE" ? 38 : 30, 0);
        if (r.Kind is "ARC" or "CIRCLE") return ([CircleOrArc(r, id, sign)], plane, sign < 0);

        int flags = r.Integer(70, 0);
        if ((flags & ~(1 | 128)) != 0)
            throw new DxfProblem("Пространственная полилиния, сетка или сглаженная кривая.", r.Line);

        var points = r.Kind == "LWPOLYLINE" ? Light(r, sign) : Classic(r, vertices, sign);
        int count = points.Count - ((flags & 1) == 1 ? 0 : 1);
        if (points.Count < 2 || count > GeometryBuilder.MaxElements)
            throw new DxfProblem("Неверное или слишком большое число вершин.", r.Line);
        var edges = new List<Edge>(count);
        for (int i = 0; i < count; ++i)
        {
            var start = points[i];
            var end = points[(i + 1) % points.Count];
            edges.Add(start.Bulge == 0 ? Line(id, i, start.Point, end.Point) : Bulge(id, i, start, end.Point));
        }
        return (edges, plane, sign < 0);
    }

    private static Edge Line(string id, int index, Point2 start, Point2 end)
    {
        var d = end - start;
        if (!Finite(d) || d == default) throw new DxfProblem("Недопустимая длина прямой.");
        return new(id, index, start, end, Math.Atan2(d.Y, d.X));
    }

    private static Edge CircleOrArc(Record record, string id, int sign)
    {
        var c = new Point2(sign * record.Number(10), record.Number(20));
        double r = record.Number(40);
        if (r <= 0) throw new DxfProblem("Радиус должен быть положительным.", record.Line);
        bool circle = record.Kind == "CIRCLE";
        if (circle && (record.One(50) is not null || record.One(51) is not null))
            throw new DxfProblem("Указаны углы ARC для полной окружности CIRCLE.", record.Line);
        double start = 0, sweep = Math.Tau;
        if (!circle)
        {
            double a = record.Number(50) % 360, b = record.Number(51) % 360;
            double degrees = (b - a) % 360;
            if (degrees < 0) degrees += 360;
            start = a * (Math.PI / 180);
            sweep = degrees * (Math.PI / 180);
            if (!(sweep > 0 && sweep < Math.Tau))
                throw new DxfProblem("У ARC должен быть ненулевой неполный охват. Для полного круга нужен CIRCLE.");
        }
        var (sin, cos) = Math.SinCos(start);
        var p = c + new Point2(sign * cos, sin) * r;
        var q = circle ? p : c + new Point2(sign * Math.Cos(start + sweep), Math.Sin(start + sweep)) * r;
        if (!Finite(p) || !Finite(q) || (!circle && p == q)) throw new DxfProblem("Неразрешимая геометрия дуги.");
        return new(id, 0, p, q, Math.Atan2(cos, -sign * sin), sign * sweep, r, c);
    }

    private static Edge Bulge(string id, int index, Vertex start, Point2 end)
    {
        double b = start.Bulge;
        var delta = end - start.Point;
        double chord = double.Hypot(delta.X, delta.Y);
        double sweep = 4 * Math.Atan(b);
        double radius = chord / 4 * (Math.Abs(b) + 1 / Math.Abs(b));
        if (chord <= 0 || !double.IsFinite(radius) || radius <= 0 || sweep == 0 || Math.Abs(sweep) >= Math.Tau)
            throw new DxfProblem("Не удаётся однозначно восстановить дугу по хорде и bulge.");
        var mid = start.Point + delta * .5;
        var center = mid + new Point2(-delta.Y, delta.X) * ((1 / b - b) / 4);
        if (!Finite(center)) throw new DxfProblem("Переполнение при вычислении центра дуги.");
        double heading = Math.Atan2(delta.Y, delta.X) - sweep / 2;
        return new(id, index, start.Point, end, heading, sweep, radius, center);
    }

    private static List<Vertex> Light(Record r, int sign)
    {
        int expected = r.Integer(90, -1);
        if (expected is < 2 or > GeometryBuilder.MaxElements + 1 || r.One(30) is not null || r.Number(43, 0) != 0)
            throw new DxfProblem("Неподдерживаемое число вершин, ширина или высота LWPOLYLINE.", r.Line);
        var vertices = new List<Vertex>(expected);
        double? x = null, y = null, b = null;
        foreach (var g in r.Groups)
        {
            switch (g.Code)
            {
                case 10:
                    Finish();
                    x = g.Number();
                    break;
                case 20 when x is not null && y is null: y = g.Number(); break;
                case 42 when x is not null && b is null: b = g.Number(); break;
                case 20 or 42: throw new DxfProblem("Несогласованные координаты или bulge вершины.", g.Line);
                case 40 or 41 when g.Number() != 0:
                    throw new DxfProblem("Полилиния с ненулевой шириной.", g.Line);
            }
        }
        Finish();
        if (vertices.Count != expected) throw new DxfProblem("Число вершин не совпадает с группой 90.", r.Line);
        return vertices;

        void Finish()
        {
            if (x is null) return;
            if (y is null || vertices.Count >= expected) throw new DxfProblem("Неверная вершина LWPOLYLINE.", r.Line);
            vertices.Add(new(new Point2(sign * x.Value, y.Value), sign * (b ?? 0)));
            x = y = b = null;
        }
    }

    private static List<Vertex> Classic(Record r, List<Record> children, int sign)
    {
        if (r.Integer(71, 0) != 0 || r.Integer(72, 0) != 0 || r.Integer(73, 0) != 0 ||
            r.Integer(74, 0) != 0 || r.Integer(75, 0) != 0)
            throw new DxfProblem("Параметры сетки несовместимы с плоской POLYLINE.", r.Line);
        if (r.Number(10, 0) != 0 || r.Number(20, 0) != 0 || r.Number(40, 0) != 0 || r.Number(41, 0) != 0 ||
            children.Count > GeometryBuilder.MaxElements + 1)
            throw new DxfProblem("Неподдерживаемые параметры POLYLINE.", r.Line);
        string? layer = r.One(8)?.Value;
        var vertices = new List<Vertex>(children.Count);
        foreach (var v in children)
        {
            ValidateClass(v);
            string? childLayer = v.One(8)?.Value;
            if (childLayer is not null and not "0" && !childLayer.Equals(layer, StringComparison.OrdinalIgnoreCase))
                throw new DxfProblem("Слой вершины отличается от слоя POLYLINE.", v.Line);
            if (v.Integer(70, 0) != 0 || v.Number(30, 0) != 0 || v.Number(40, 0) != 0 ||
                v.Number(41, 0) != 0 || v.Number(38, 0) != 0 || v.Number(39, 0) != 0 || v.One(50) is not null ||
                v.Groups.Any(g => g.Code is 71 or 72 or 73 or 74 or 210 or 220 or 230))
                throw new DxfProblem("Вершина не является плоской точкой POLYLINE.", v.Line);
            vertices.Add(new(new Point2(sign * v.Number(10), v.Number(20)), sign * v.Number(42, 0)));
        }
        return vertices;
    }

    // DXF R12 can have no subclass markers. Where a marker exists it may not
    // contradict the top-level type and silently pass as a supported curve.
    private static void ValidateClass(Record r)
    {
        foreach (var group in r.Groups)
        {
            if (group.Code != 100) continue;
            var name = group.Value.ToUpperInvariant();
            if (name == "ACDBENTITY") continue;
            bool supported = r.Kind switch
            {
                "LINE" => name == "ACDBLINE",
                "CIRCLE" => name == "ACDBCIRCLE",
                "ARC" => name is "ACDBCIRCLE" or "ACDBARC",
                "LWPOLYLINE" => name == "ACDBPOLYLINE",
                "POLYLINE" => name == "ACDB2DPOLYLINE",
                "VERTEX" => name is "ACDBVERTEX" or "ACDB2DVERTEX",
                _ => false
            };
            if (!supported)
                throw new DxfProblem($"Неподдерживаемый подкласс {group.Value} для {r.Kind}.", group.Line);
        }
    }

    private static bool Finite(Point2 point) => double.IsFinite(point.X) && double.IsFinite(point.Y);
}
