using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using BendCalc.Infrastructure.Export;
using BendCalc.Spatial;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

internal sealed record TubeEntry(string Id, bool IsArc, string Size, string Turn, string Roll);
internal sealed record TubeProperty(string Key, string Label, string Unit = "", string Initial = "", int Limit = 64);

internal sealed record TubeDraft(string Version, string Shape, string MassKey, bool UseEnds, bool Example,
    ImmutableDictionary<string, string> Inputs, ImmutableArray<TubeEntry> Links,
    string? Confirmed = null, ReportIdentity? Identity = null)
{
    internal const string CurrentVersion = "1.0.0";
    internal const int MaxLinks = 512;
    internal static readonly TubeProperty[] Specs =
    [
        new("x","X · Начало", "мм","0"), new("y","Y · Начало","мм","0"), new("z","Z · Начало","мм","0"),
        new("tx","Касательная X","","1"), new("ty","Касательная Y","","0"), new("tz","Касательная Z","","0"),
        new("nx","Нормаль плоскости X","","0"), new("ny","Нормаль плоскости Y","","0"),
        new("nz","Нормаль плоскости Z","","1"),
        new("diameter","D · Наружный диаметр","мм"), new("wall","t · Толщина стенки","мм"),
        new("profile","Обозначение профиля",Limit:150), new("width","b · Наружная ширина","мм"),
        new("height","h · Наружная высота","мм"), new("orientation","Ориентация ширины в начале γ","°"),
        new("first","Начальный торец","мм"), new("last","Конечный торец","мм"),
        new("basis","Основание торцевых припусков", Limit:256), new("operation","Операция", Limit:200),
        new("mid","ID материала", Limit:100), new("name","Обозначение материала", Limit:150),
        new("state","Состояние поставки", Limit:150), new("density","Плотность","кг/м³"),
        new("linear","Погонная масса","кг/м"), new("source","Источник свойств", Limit:500),
        new("version","Версия или дата",Limit:100), new("comment","Комментарий (необязательно)", Limit:500),
        new("area","Действительная площадь профиля","мм²"), new("areaSource","Источник площади", Limit:500),
        new("areaVersion","Редакция площади", Limit:100)
    ];
    internal static TubeDraft Empty { get; } = new(CurrentVersion, "round", "none", false, false,
        Specs.ToImmutableDictionary(x => x.Key, x => x.Initial), []);
    internal static TubeDraft Demo { get; } = Empty with
    {
        Example = true, Inputs = Empty.Inputs.SetItem("diameter", "6").SetItem("wall", "1"),
        Links =
        [
            new("S1", false, "20", "", ""), new("A1", true, "10", "90", "0"), new("S2", false, "5", "", ""),
            new("A2", true, "10", "90", "90"), new("S3", false, "10", "", "")
        ]
    };

    internal void Validate()
    {
        static bool Ok(string? value, int length = 64) =>
            value != null && value.Length <= length && !value.Any(char.IsControl);
        if (Version != CurrentVersion || Shape is not ("round" or "profile") ||
            MassKey is not ("none" or "density" or "linear") || Inputs.Count != Specs.Length ||
            Specs.Any(f => !Inputs.TryGetValue(f.Key, out var v) || !Ok(v, f.Limit)) ||
            Links.IsDefault || Links.Length > MaxLinks || Confirmed != null &&
                (Confirmed.Length != 64 || !Confirmed.All(char.IsAsciiHexDigit))) throw Bad();
        HashSet<string> ids = [];
        foreach (var row in Links)
            if (row == null || !Ok(row.Id, 16) || row.Id.Length < 2 || !ids.Add(row.Id) ||
                row.Id[0] != (row.IsArc ? 'A' : 'S') || !row.Id[1..].All(char.IsAsciiDigit) ||
                !Ok(row.Size) || !Ok(row.Turn) || !Ok(row.Roll) ||
                !row.IsArc && (row.Turn != "" || row.Roll != "")) throw Bad();
        if (Identity != null) Workspace.ValidateIdentity(Identity);
        static FormatException Bad() => new("Недопустимая карта пространственной гибки.");
    }
}

public sealed class TubeRow : Observable
{
    private TubeEntry row;
    private readonly Action<TubeEntry> update;
    internal TubeRow(TubeEntry item, Action<TubeEntry> change) { row = item; update = change; }
    public string Id => row.Id;
    public bool IsArc => row.IsArc;
    public string Kind => IsArc ? "Гиб" : "Прямая";
    public string SizeLabel => Id + (IsArc ? " · радиус оси, мм" : " · длина, мм");
    public string TurnLabel => Id + " · поворот касательной, °";
    public string RollLabel => Id + " · разворот плоскости, °";
    public string Size { get => row.Size; set => Change(row with { Size = value ?? "" }); }
    public string Turn { get => row.Turn; set { if (IsArc) Change(row with { Turn = value ?? "" }); } }
    public string Roll { get => row.Roll; set { if (IsArc) Change(row with { Roll = value ?? "" }); } }
    private void Change(TubeEntry value, [CallerMemberName] string property = "")
    {
        if (value == row) return;
        row = value;
        update(row);
        Changed(property);
    }
}

public sealed record TubeMapRow(int Number, TubeSegment Segment)
{
    internal static string Point(Point3 p) => $"({Display(p.X, 7)}; {Display(p.Y, 7)}; {Display(p.Z, 7)})";
    internal static string Exact(Point3 p) => $"({Raw(p.X)}; {Raw(p.Y)}; {Raw(p.Z)})";
    private static string Degrees(double? turn) => turn is double q ? Display(double.RadiansToDegrees(q), 7) + "°" : "—";
    public string Id => Segment.Id;
    public string Kind => Segment.Center != null ? "Гиб" : "Прямая";
    public string From => Point(Segment.Start);
    public string To => Point(Segment.End);
    public string Center => Segment.Center is Point3 c ? Point(c) : "—";
    public string Entry => Point(Segment.StartTangent);
    public string Exit => Point(Segment.EndTangent);
    public string Normal => Point(Segment.PlaneNormal);
    public string Radius => Segment.CenterRadiusMm is double radius ? Display(radius, 7) : "—";
    public string Roll => Degrees(Segment.PlaneRollRad);
    public string Turn => Degrees(Segment.TurnRad);
    public string Length => Display(Segment.LengthMm, 7);
    public string Formula => Segment.TurnRad is double turn
        ? $"{Raw(Segment.CenterRadiusMm!.Value)} мм × |{Raw(turn)} рад| = {Raw(Segment.LengthMm)} мм"
        : $"L = {Raw(Segment.LengthMm)} мм";
}
