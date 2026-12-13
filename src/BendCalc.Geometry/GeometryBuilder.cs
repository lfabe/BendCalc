using static BendCalc.Geometry.GeometryRules;
using static BendCalc.Geometry.Plane;

namespace BendCalc.Geometry;

/// <summary>Pure, stateless analytic builder. No unit rounding, drawing or technological corrections.</summary>
public sealed class GeometryBuilder : IGeometryBuilder
{
    public const int MaxElements = 2048;

    public GeometryOutcome Build(TemplateRequest request, Tolerances? tolerances = null)
    {
        try
        {
            if (request is null) throw Missing("template");
            var t = Validate(tolerances);
            double h = SectionWidth(request.Section);
            var chain = new TemplateResolver(request, h, t).Resolve();
            return Trace(chain, h, t, request);
        }
        catch (GeometryFault fault)
        {
            return new(null, [fault.Diagnostic]);
        }
    }

    public GeometryOutcome Build(ChainRequest request, Tolerances? tolerances = null)
    {
        try
        {
            if (request is null) throw Missing("chain");
            return Trace(request, SectionWidth(request.Section), Validate(tolerances), null);
        }
        catch (GeometryFault fault)
        {
            return new(null, [fault.Diagnostic]);
        }
    }

    private static Tolerances Validate(Tolerances? supplied)
    {
        var t = supplied ?? new Tolerances();
        Positive(t.PositionMm, nameof(t.PositionMm));
        if (!double.IsFinite(t.AngleRadians) || t.AngleRadians <= 0 || t.AngleRadians >= HalfPi)
            throw Angle(nameof(t.AngleRadians));
        return t;
    }

    private static GeometryOutcome Trace(ChainRequest input, double h, Tolerances t, TemplateRequest? template)
    {
        if (input.Elements is null || input.Elements.Count == 0) throw Missing("elements");
        if (input.Elements.Count > MaxElements)
            throw new GeometryFault("BC-004", "elements", "Превышен лимит сложности цепочки.",
                $"Используйте не более {MaxElements} аналитических звеньев.");
        if (!input.Origin.Finite()) throw Size("origin");
        if (!double.IsFinite(input.HeadingRadians)) throw Angle("heading");
        if (h <= t.PositionMm || !double.IsFinite(2 * h)) throw Size("section");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var axis = new Segment[input.Elements.Count];
        double heading = Heading(input.HeadingRadians);
        var p = input.Origin;
        double lines = 0, arcs = 0, included = 0;
        bool partial = false;
        for (int i = 0; i < axis.Length; ++i)
        {
            var item = input.Elements[i] ?? throw Missing($"elements[{i}]");
            if (string.IsNullOrWhiteSpace(item.Id)) throw Missing($"elements[{i}].id");
            if (!ids.Add(item.Id)) throw Basis(item.Id);
            var next = item switch
            {
                Straight s => Primitives.Line(s, p, heading, t),
                Arc a => Primitives.Bend(a, p, heading, h, input.Mirror, input.Closed && axis.Length == 1, t),
                _ => throw Basis(item.Id)
            };
            axis[i] = next;
            if (next.IsArc) arcs += next.Length;
            else lines += next.Length;
            if (next.Included) included += next.Length;
            else partial = true;
            if (!double.IsFinite(arcs + lines) || !double.IsFinite(included)) throw Size(item.Id);
            p = next.End;
            heading = next.EndHeadingRadians;
        }

        if (input.Closed) CheckSeam(axis, t);
        if (input.Reverse)
        {
            Array.Reverse(axis);
            for (int i = 0; i < axis.Length; ++i)
                axis[i] = Primitives.Reverse(axis[i]);
        }

        var axisBounds = Collision.Validate(axis, input.Closed, material: false, t);
        var left = new Segment[axis.Length];
        var right = new Segment[axis.Length];
        for (int i = 0; i < axis.Length; ++i)
        {
            left[i] = Primitives.Offset(axis[i], h, t);
            right[i] = Primitives.Offset(axis[i], -h, t);
        }

        Segment[] caps;
        Bounds2 materialBounds;
        if (input.Closed)
        {
            caps = [];
            // An angular residual moves the two offsets in opposite directions by up to h*delta.
            // The axis can pass its check while one (or both) of these loops is still open.
            CheckSeam(left, t);
            CheckSeam(right, t);
            // The two loops are separate. Connecting them by a radial "cut" would be fictitious.
            var l = Collision.Validate(left, true, material: true, t);
            var r = Collision.Validate(right, true, material: true, t);
            Collision.Between(left, right, t);
            materialBounds = Primitives.Union(l, r);
        }
        else
        {
            caps =
            [
                Primitives.Cap("start", right[0].Start, left[0].Start, axis[0].StartHeadingRadians + HalfPi, 2 * h, t),
                Primitives.Cap("end", left[^1].End, right[^1].End, axis[^1].EndHeadingRadians - HalfPi, 2 * h, t)
            ];
            Segment[] boundary = [.. left, caps[1], .. right.Reverse().Select(Primitives.Reverse), caps[0]];
            materialBounds = Collision.Validate(boundary, true, material: true, t);
        }

        var geometry = new GeometryModel(template?.TemplateId, template?.Version,
            Array.AsReadOnly(axis), Array.AsReadOnly(left), Array.AsReadOnly(right), Array.AsReadOnly(caps),
            axisBounds, materialBounds, h, lines, arcs, lines + arcs, partial ? included : lines + arcs,
            partial, input.Closed)
        {
            Projection = template is null ? null : new ProjectionContext(template.Section, template.Origin,
                template.RotationRadians, template.Mirror, template.Reverse, t)
        };
        return new(geometry, []);
    }

    private static void CheckSeam(Segment[] path, Tolerances t)
    {
        var first = path[0];
        var last = path[^1];
        if ((last.End - first.Start).Norm() > t.PositionMm ||
            Math.Abs(Heading(last.EndHeadingRadians - first.StartHeadingRadians)) > t.AngleRadians)
            throw Join(last.Id + "/" + first.Id);
    }
}
