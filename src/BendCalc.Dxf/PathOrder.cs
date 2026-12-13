using BendCalc.Geometry;

namespace BendCalc.Dxf;

/// <summary>Single unbranched edge path. No vertex snapping, stitching or nearest-neighbour search.</summary>
internal static class PathOrder
{
    private sealed class Node(Point2 p)
    {
        internal Point2 Point { get; } = p;
        internal List<int> Edges { get; } = [];
    }

    internal static (Edge[] Path, bool Closed) Arrange(List<Edge> edges, bool reverse, Tolerances t)
    {
        var nodes = new List<Node>();
        var begin = new Node[edges.Count];
        var end = new Node[edges.Count];
        for (int i = 0; i < edges.Count; ++i)
        {
            begin[i] = Link(edges[i].Start, i);
            end[i] = Link(edges[i].End, i);
        }

        var terminals = nodes.Where(n => n.Edges.Count == 1).ToArray();
        if (terminals.Length is not (0 or 2))
            throw new DxfProblem("Выбрано несколько цепочек или обнаружен разрыв.", target: "selection");
        bool closed = terminals.Length == 0;
        // Prefer the first source edge in its original orientation. If that one lies in
        // the middle, start at the first free endpoint in file order, not dictionary order.
        var current = closed ? begin[0] : terminals[0];
        var path = new Edge[edges.Count];
        var seen = new bool[edges.Count];
        for (int i = 0; i < path.Length; ++i)
        {
            int index = current.Edges.FirstOrDefault(n => !seen[n], -1);
            if (index < 0) throw new DxfProblem("Не все выбранные объекты образуют единую цепочку.", target: "selection");
            seen[index] = true;
            bool forward = begin[index] == current;
            path[i] = forward ? edges[index] : Reverse(edges[index]);
            current = forward ? end[index] : begin[index];
        }
        if (reverse)
        {
            Array.Reverse(path);
            for (int i = 0; i < path.Length; ++i) path[i] = Reverse(path[i]);
        }

        for (int i = 0; i < path.Length - (closed ? 0 : 1); ++i)
        {
            var a = path[i];
            var b = path[(i + 1) % path.Length];
            if (Distance(a.End, b.Start) > t.PositionMm ||
                Math.Abs(Math.IEEERemainder(a.Heading + a.Sweep - b.Heading, Math.Tau)) > t.AngleRadians)
                throw new DxfProblem("Разрыв или несовпадение касательных.", target: a.Id + "/" + b.Id,
                    code: "BC-006", hint: "Выберите одну гладкую ось. Пропущенный гиб не достраивается.");
        }
        return (path, closed);

        Node Link(Point2 p, int i)
        {
            Node? match = null;
            foreach (var node in nodes)
            {
                if (Math.Abs(node.Point.X - p.X) > t.PositionMm || Math.Abs(node.Point.Y - p.Y) > t.PositionMm
                    || Distance(node.Point, p) > t.PositionMm) continue;
                if (match is not null)
                    throw new DxfProblem("Неоднозначное совпадение нескольких концов.", target: edges[i].Id);
                match = node;
            }
            if (match is null)
            {
                match = new Node(p);
                nodes.Add(match);
            }
            if (match.Edges.Count > 1)
                throw new DxfProblem("Ветвление: в точке сходятся более двух звеньев.", target: edges[i].Id);
            match.Edges.Add(i);
            return match;
        }
    }

    private static Edge Reverse(Edge e) => e with
    {
        Start = e.End, End = e.Start,
        Heading = Math.IEEERemainder(e.Heading + e.Sweep + Math.PI, Math.Tau),
        Sweep = -e.Sweep, Reversed = !e.Reversed
    };

    internal static double Distance(Point2 a, Point2 b) => double.Hypot(a.X - b.X, a.Y - b.Y);
}
