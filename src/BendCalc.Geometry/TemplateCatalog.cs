using System.Collections.ObjectModel;

namespace BendCalc.Geometry;

/// <summary>Exactly one of Keys must be supplied, with the indicated unit.</summary>
public sealed record TemplateField(string Unit, IReadOnlyList<string> Keys);
public sealed record TemplateLayout(string Basis, string? Variant, IReadOnlyList<TemplateField> Fields);
public sealed record TemplateInfo(
    string Id, string Name, string Version, IReadOnlyList<TemplateLayout> Layouts,
    IReadOnlyDictionary<string, double> Defaults);

/// <summary>Immutable, explicit input schemas. Defaults describe the first layout, never a fallback.</summary>
public static class TemplateCatalog
{
    public static IReadOnlyList<TemplateInfo> All { get; } = Array.AsReadOnly<TemplateInfo>(
    [
        Define("GEO-T01", "Прямой пруток",
            [Layout("tangent", ["L"])],
            ("L", 120)),

        Define("GEO-T02", "Г-образный",
            [Layout("tangent", ["A", "B"], Radius(), Degrees("alpha", "beta")),
             Layout("axisVertex", ["V1", "V2"], Radius(), Degrees("alpha", "beta"))],
            ("A", 40), ("B", 25), ("R", 8), ("alpha", 60)),

        Define("GEO-T03", "П-образный симметричный",
            [Layout("tangent", ["H", "B"], Radius()),
             Layout("outer", ["Hout", "W"], Radius()),
             Layout("axis", ["Hax", "Wax"], Radius()),
             Layout("inner", ["Hin", "Win"], Radius())],
            ("H", 50), ("B", 80), ("Rin", 3)),

        Define("GEO-T04", "П-образный несимметричный",
            [Layout("tangent", ["H1", "B", "H2"], Radius("1"), Radius("2")),
             Layout("outer", ["Hout1", "W", "Hout2"], Radius("1"), Radius("2"))],
            ("H1", 45), ("B", 70), ("H2", 56), ("R1", 6), ("R2", 9)),

        Define("GEO-T05", "Z-образный", InclinedLayouts("A", "B", "C"),
            ("A", 25), ("B", 36), ("C", 28), ("R1", 7), ("R2", 10), ("alpha1", 60), ("alpha2", 60)),

        Define("GEO-T06", "Скоба с отогнутыми концами",
            [Layout("tangent", ["A", "H1", "B", "H2", "C"], Radius("1"), Radius("2"), Radius("3"), Radius("4")),
             Layout("outer", ["E1", "D1", "Wlegs", "D2", "E2"], Radius("1"), Radius("2"), Radius("3"), Radius("4"))],
            ("A", 20), ("H1", 30), ("B", 70), ("H2", 35), ("C", 24), ("R1", 6), ("R2", 7), ("R3", 8), ("R4", 9)),

        Define("GEO-T07", "J-образный крюк",
            [Layout("tangent", ["A", "C"], Radius())],
            ("A", 52), ("C", 19), ("R", 12)),

        Define("GEO-T08", "U-образный возврат",
            [Layout("tangent", [], Radius()) with { Variant = "arcOnly" },
             Layout("tangent", ["H"], Radius()) with { Variant = "equalLegs" }],
            ("R", 10)),

        Define("GEO-T09", "Дуга / сегмент кольца",
            [Layout("tangent", [], Radius(), Degrees("phi"))],
            ("R", 20), ("phi", 270)),

        Define("GEO-T10", "Трапецеидальная скоба", InclinedLayouts("H1", "B", "H2"),
            ("H1", 40), ("B", 65), ("H2", 35), ("R1", 8), ("R2", 10), ("alpha1", 60), ("alpha2", 45))
    ]);

    private static TemplateInfo Define(string id, string name, TemplateLayout[] layouts,
        params (string Key, double Value)[] defaults) =>
        new(id, name, "1.0.0", Array.AsReadOnly(layouts),
            new ReadOnlyDictionary<string, double>(defaults.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)));

    private static TemplateField Radius(string suffix = "") =>
        new("mm", Array.AsReadOnly<string>(["R" + suffix, "Rin" + suffix, "Rout" + suffix]));

    private static TemplateField Degrees(params string[] keys) => new("deg", Array.AsReadOnly(keys));

    private static TemplateLayout Layout(string basis, string[] lengths, params TemplateField[] other) =>
        new(basis, null, Array.AsReadOnly(
            lengths.Select(key => new TemplateField("mm", Array.AsReadOnly<string>([key]))).Concat(other).ToArray()));

    private static TemplateLayout[] InclinedLayouts(params string[] lengths) =>
    [
        Layout("tangent", lengths, Radius("1"), Radius("2"), Degrees("alpha1"), Degrees("alpha2")),
        Layout("axisVertex", ["V1", "V2", "V3"], Radius("1"), Radius("2"), Degrees("alpha1"), Degrees("alpha2"))
    ];
}
