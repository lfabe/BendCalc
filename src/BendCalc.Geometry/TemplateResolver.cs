using static BendCalc.Geometry.GeometryRules;
using static BendCalc.Geometry.Plane;

namespace BendCalc.Geometry;

/// <summary>Converts an explicit dimension scheme to tangent lengths and axis radii.</summary>
internal sealed class TemplateResolver
{
    private readonly TemplateRequest request;
    private readonly double h;
    private readonly Tolerances tolerance;
    private readonly Dictionary<string, double> values = new(StringComparer.Ordinal);
    private readonly List<ChainElement> elements = [];
    private int straights;
    private int bends;

    internal TemplateResolver(TemplateRequest request, double halfWidth, Tolerances tolerance)
    {
        this.request = request;
        h = halfWidth;
        this.tolerance = tolerance;
        var definition = TemplateCatalog.All.FirstOrDefault(t => t.Id == request.TemplateId)
            ?? throw Basis("templateId");
        if (request.Version != definition.Version)
            throw new GeometryFault("BC-016", "version", "Версия шаблона недоступна.",
                "Откройте архивный результат или явно выберите совместимую версию.");
        var layout = definition.Layouts.FirstOrDefault(l => l.Basis == request.Basis && l.Variant == request.Variant)
            ?? throw Basis("basis/variant");
        if (request.Parameters is null) throw Missing("parameters");

        // Validate the complete input set first, so mixing two bases cannot pass unnoticed.
        foreach (var (key, value) in request.Parameters)
        {
            if (string.IsNullOrEmpty(key) || !layout.Fields.Any(f => f.Keys.Contains(key))
                || !values.TryAdd(key, value)) throw Basis(key ?? "parameters");
        }
        foreach (var field in layout.Fields)
        {
            int count = field.Keys.Count(values.ContainsKey);
            if (count == 0) throw Missing(string.Join("/", field.Keys));
            if (count > 1) throw Basis(string.Join("/", field.Keys));
        }
    }

    private double L(string key) => Positive(values[key], key);

    private double R(string index = "")
    {
        if (values.TryGetValue("R" + index, out double axis))
            return AxisRadius(axis, RadiusBasis.Axis, h, "R" + index);
        if (values.TryGetValue("Rin" + index, out double inner))
            return AxisRadius(inner, RadiusBasis.Inner, h, "Rin" + index);
        return AxisRadius(values["Rout" + index], RadiusBasis.Outer, h, "Rout" + index);
    }

    private double Turn(string key, double upper)
    {
        double angle = values[key];
        if (!double.IsFinite(angle) || angle <= 0 || angle >= upper) throw Angle(key);
        double radians = angle * Degrees;
        if (radians <= 0 || radians >= upper * Degrees) throw Angle(key);
        return radians;
    }

    private double Available(string key, double deduction)
    {
        double result = L(key) - deduction;
        return double.IsFinite(result) && result > tolerance.PositionMm ? result : throw Gap(key);
    }

    private void S(double length, string dimension) =>
        elements.Add(new Straight($"S{++straights}", length, dimension));

    private void A(double radius, double sweep) =>
        elements.Add(new Arc($"A{++bends}", radius, sweep));

    internal ChainRequest Resolve()
    {
        double heading = 0;
        switch (request.TemplateId)
        {
            case "GEO-T01":
                S(L("L"), "L");
                break;
            case "GEO-T02":
                Elbow();
                break;
            case "GEO-T03":
                heading = -HalfPi;
                Symmetric();
                break;
            case "GEO-T04":
                heading = -HalfPi;
                Asymmetric();
                break;
            case "GEO-T05":
                heading = Inclined(trapezoid: false);
                break;
            case "GEO-T06":
                Feet();
                break;
            case "GEO-T07":
                heading = -HalfPi;
                S(L("A"), "A");
                A(R(), Math.PI);
                S(L("C"), "C");
                break;
            case "GEO-T08":
                heading = -HalfPi;
                bool legs = request.Variant == "equalLegs";
                if (legs) S(L("H"), "H");
                A(R(), Math.PI);
                if (legs) S(L("H"), "H");
                break;
            case "GEO-T09":
                A(R(), Turn("phi", 360));
                break;
            case "GEO-T10":
                heading = Inclined(trapezoid: true);
                break;
            default:
                throw Basis("templateId");
        }

        return new(elements, request.Section, request.Origin,
            heading + Heading(request.RotationRadians), request.Mirror, request.Reverse);
    }

    private void Elbow()
    {
        double angle = values.ContainsKey("alpha") ? Turn("alpha", 180) : Math.PI - Turn("beta", 180);
        // A tiny positive included angle may disappear in the subtraction. A return is
        // a different topology, and must never be emitted by an elbow.
        if (angle <= 0 || angle >= Math.PI) throw Angle("beta");
        double r = R();
        bool vertex = request.Basis == "axisVertex";
        double t = vertex ? r * Math.Tan(angle / 2) : 0;
        S(vertex ? Available("V1", t) : L("A"), "A");
        A(r, angle);
        S(vertex ? Available("V2", t) : L("B"), "B");
    }

    private void Symmetric()
    {
        double r = R();
        var (leg, bridge) = request.Basis switch
        {
            "tangent" => (L("H"), L("B")),
            "outer" => (Available("Hout", r + h), Available("W", 2 * (r + h))),
            "axis" => (Available("Hax", r), Available("Wax", 2 * r)),
            "inner" => (Available("Hin", r - h), Available("Win", 2 * (r - h))),
            _ => throw Basis("basis")
        };
        S(leg, "H");
        A(r, HalfPi);
        S(bridge, "B");
        A(r, HalfPi);
        S(leg, "H");
    }

    private void Asymmetric()
    {
        double r1 = R("1"), r2 = R("2");
        bool outer = request.Basis == "outer";
        S(outer ? Available("Hout1", r1 + h) : L("H1"), "H1");
        A(r1, HalfPi);
        S(outer ? Available("W", r1 + r2 + 2 * h) : L("B"), "B");
        A(r2, HalfPi);
        S(outer ? Available("Hout2", r2 + h) : L("H2"), "H2");
    }

    private double Inclined(bool trapezoid)
    {
        string first = trapezoid ? "H1" : "A", last = trapezoid ? "H2" : "C";
        double max = trapezoid ? 90 : 180;
        double q1 = Turn("alpha1", max), q2 = Turn("alpha2", max);
        double r1 = R("1"), r2 = R("2");
        bool vertex = request.Basis == "axisVertex";
        double t1 = vertex ? r1 * Math.Tan(q1 / 2) : 0;
        double t2 = vertex ? r2 * Math.Tan(q2 / 2) : 0;
        S(vertex ? Available("V1", t1) : L(first), first);
        A(r1, q1);
        S(vertex ? Available("V2", t1 + t2) : L("B"), "B");
        A(r2, trapezoid ? q2 : -q2);
        S(vertex ? Available("V3", t2) : L(last), last);
        return trapezoid ? -q1 : 0;
    }

    private void Feet()
    {
        double r1 = R("1"), r2 = R("2"), r3 = R("3"), r4 = R("4");
        bool outer = request.Basis == "outer";
        S(outer ? Available("E1", r1 - h) : L("A"), "A");
        A(r1, -HalfPi);
        S(outer ? Available("D1", r1 + r2 + 2 * h) : L("H1"), "H1");
        A(r2, HalfPi);
        S(outer ? Available("Wlegs", r2 + r3 + 2 * h) : L("B"), "B");
        A(r3, HalfPi);
        S(outer ? Available("D2", r3 + r4 + 2 * h) : L("H2"), "H2");
        A(r4, -HalfPi);
        S(outer ? Available("E2", r4 - h) : L("C"), "C");
    }
}
