using System.Collections.ObjectModel;
using static BendCalc.Geometry.Plane;

namespace BendCalc.Geometry;

/// <summary>
/// Exact input-scheme conversion from physical segments, independent of screen coordinates,
/// placement and traversal. No projection between different topologies (e.g. U with/without legs).
/// </summary>
public static class TemplateProjector
{
    /// <param name="model">A valid catalog result.</param>
    /// <param name="target">A layout of the same catalog entry.</param>
    /// <param name="preferredKeys">One choice per alternative field. Without a preference,
    /// use the first choice (axis radius or turn angle). Old linear keys do not select a new basis.</param>
    public static IReadOnlyDictionary<string, double> Project(GeometryModel model, TemplateLayout target,
        IEnumerable<string>? preferredKeys = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(target);
        var info = TemplateCatalog.All.SingleOrDefault(t => t.Id == model.TemplateId && t.Version == model.TemplateVersion);
        if (info is null || !info.Layouts.Contains(target))
            throw new ArgumentException("Схема не принадлежит исходному шаблону.", nameof(target));
        if (info.Id == "GEO-T08" && ((target.Variant == "equalLegs") != (model.Segments.Count == 3)))
            throw new ArgumentException("Смена топологии требует отдельного ввода размеров.", nameof(target));

        var preferred = preferredKeys?.ToHashSet(StringComparer.Ordinal) ?? [];
        var segments = model.Segments.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var field in target.Fields)
        {
            var choices = field.Keys.Where(preferred.Contains).ToArray();
            if (choices.Length > 1)
                throw new ArgumentException("Указаны несовместимые размерные базы.", nameof(preferredKeys));
            string key = choices.FirstOrDefault() ?? field.Keys[0];
            double value = Value(model.TemplateId!, segments, model.HalfWidth, key);
            if (!double.IsFinite(value) || value <= 0)
                throw new ArgumentException("Размер не представим в целевой базе.", nameof(target));
            result.Add(key, value);
        }
        VerifyProjection(model, target, result);
        return new ReadOnlyDictionary<string, double>(result);
    }

    private static void VerifyProjection(GeometryModel original, TemplateLayout target,
        IReadOnlyDictionary<string, double> values)
    {
        var context = original.Projection ??
            throw new ArgumentException("Для смены базы необходима пересчитанная модель.", nameof(original));
        var t = context.Tolerances;
        var input = new TemplateRequest(original.TemplateId!, values, context.Section, target.Basis,
            target.Variant, original.TemplateVersion!, context.Origin, context.RotationRadians,
            context.Mirror, context.Reverse);

        // Test the actual public input path, including conversion from the proposed degree fields.
        // A finite virtual dimension can still erase a small tangent length by cancellation.
        var outcome = new GeometryBuilder().Build(input, t);
        if (outcome.Model is not { } rebuilt || !Close(original.Length, rebuilt.Length)
            || !Equivalent(original.Segments, rebuilt.Segments)
            || !Equivalent(original.LeftBoundary, rebuilt.LeftBoundary)
            || !Equivalent(original.RightBoundary, rebuilt.RightBoundary))
            throw new ArgumentException("Смена базы не воспроизводит геометрию с заданной точностью. " +
                "Сохраните исходную базу или задайте размеры по касаниям.", nameof(target));

        double Limit(double a, double b) =>
            Math.Max(t.PositionMm, 1e-10 * Math.Max(Math.Abs(a), Math.Abs(b)));
        bool Close(double a, double b) => Math.Abs(a - b) <= Limit(a, b);

        bool Equivalent(IReadOnlyList<Segment> before, IReadOnlyList<Segment> after)
        {
            if (before.Count != after.Count) return false;
            // A far-away world origin must not enlarge the permitted error.
            double displacement = Limit(original.Length, rebuilt.Length);
            for (int i = 0; i < before.Count; ++i)
            {
                var a = before[i];
                var b = after[i];
                if (a.Id != b.Id || a.IsArc != b.IsArc || !Close(a.Length, b.Length)
                    || !Close(a.Radius ?? 0, b.Radius ?? 0)
                    || Math.Abs(a.SweepRadians - b.SweepRadians) > t.AngleRadians
                    || Math.Abs(Heading(a.StartHeadingRadians - b.StartHeadingRadians)) > t.AngleRadians
                    || Math.Abs(Heading(a.EndHeadingRadians - b.EndHeadingRadians)) > t.AngleRadians
                    || (a.Start - b.Start).Norm() > displacement || (a.End - b.End).Norm() > displacement
                    || (a.IsArc && (a.Center!.Value - b.Center!.Value).Norm() > displacement))
                    return false;
            }
            return true;
        }
    }

    private static double Value(string id, Dictionary<string, Segment> s, double h, string key)
    {
        double L(int i) => s["S" + i].Length;
        double R(int i) => s["A" + i].Radius!.Value;
        double Q(int i) => Math.Abs(s["A" + i].SweepRadians);
        double T(int i) => R(i) * Math.Tan(Q(i) / 2);

        if (key.StartsWith('R'))
        {
            double r = R(char.IsAsciiDigit(key[^1]) ? key[^1] - '0' : 1);
            return key.StartsWith("Rin", StringComparison.Ordinal) ? r - h
                : key.StartsWith("Rout", StringComparison.Ordinal) ? r + h : r;
        }
        return key switch
        {
            "alpha" or "alpha1" or "phi" => Q(1) / Degrees,
            "alpha2" => Q(2) / Degrees,
            "beta" => (Math.PI - Q(1)) / Degrees,
            "V1" => L(1) + T(1),
            "V2" => L(2) + T(1) + (id == "GEO-T02" ? 0 : T(2)),
            "V3" => L(3) + T(2),
            "Hout" or "Hout1" => L(1) + R(1) + h,
            "Hout2" => L(3) + R(2) + h,
            "W" => L(2) + R(1) + R(2) + 2 * h,
            "Wax" => L(2) + 2 * R(1),
            "Hax" => L(1) + R(1),
            "Win" => L(2) + 2 * (R(1) - h),
            "Hin" => L(1) + R(1) - h,
            "E1" => L(1) + R(1) - h,
            "E2" => L(5) + R(4) - h,
            "D1" => L(2) + R(1) + R(2) + 2 * h,
            "D2" => L(4) + R(3) + R(4) + 2 * h,
            "Wlegs" => L(3) + R(2) + R(3) + 2 * h,
            _ => s[LinkedSegments(id, key)[0]].Length
        };
    }

    /// <summary>Stable IDs in the original scheme, not indices in a reversed chain.</summary>
    public static IReadOnlyList<string> LinkedSegments(string templateId, string key)
    {
        var t = TemplateCatalog.All.SingleOrDefault(x => x.Id == templateId);
        if (t is null || !t.Layouts.Any(l => l.Fields.Any(f => f.Keys.Contains(key)))) return [];
        if (key.StartsWith('R'))
        {
            if (templateId == "GEO-T03") return ["A1", "A2"];
            return [char.IsAsciiDigit(key[^1]) ? "A" + key[^1] : "A1"];
        }
        return key switch
        {
            "alpha" or "alpha1" or "beta" or "phi" => ["A1"],
            "alpha2" => ["A2"],
            "L" or "A" => ["S1"],
            "B" when templateId == "GEO-T06" => ["S3"],
            "B" => ["S2"],
            "C" when templateId == "GEO-T06" => ["S5"],
            "C" when templateId == "GEO-T07" => ["S2"],
            "C" => ["S3"],
            "H" when templateId == "GEO-T08" => ["S1", "S2"],
            "H" => ["S1", "S3"],
            "H1" when templateId == "GEO-T06" => ["S2"],
            "H2" when templateId == "GEO-T06" => ["S4"],
            "H1" => ["S1"],
            "H2" => ["S3"],
            "V1" or "E1" or "Hout1" => ["S1", "A1"],
            "V2" when templateId == "GEO-T02" => ["A1", "S2"],
            "V2" or "D1" => ["A1", "S2", "A2"],
            "V3" or "Hout2" => ["A2", "S3"],
            "E2" => ["A4", "S5"],
            "Wlegs" => ["A2", "S3", "A3"],
            "D2" => ["A3", "S4", "A4"],
            "W" or "Wax" or "Win" => ["S1", "A1", "S2", "A2", "S3"],
            "Hout" or "Hax" or "Hin" => ["S1", "A1", "A2", "S3"],
            _ => []
        };
    }

    /// <summary>Axis intersection of the extended tangents; absent on a straight or a return.</summary>
    public static Point2? VirtualVertex(Segment bend)
    {
        double q = Math.Abs(bend.SweepRadians);
        if (bend.Radius is not double r || q <= 0 || q >= Math.PI) return null;
        var point = bend.Start + Unit(bend.StartHeadingRadians) * (r * Math.Tan(q / 2));
        return point.Finite() ? point : null;
    }
}
