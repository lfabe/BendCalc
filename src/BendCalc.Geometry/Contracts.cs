namespace BendCalc.Geometry;

/// <summary>Lengths are millimetres. Points are in a right-handed XY plane; +Y is up.</summary>
public readonly record struct Point2(double X, double Y)
{
    public static Point2 operator +(Point2 a, Point2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Point2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Point2 operator *(Point2 a, double k) => new(a.X * k, a.Y * k);
}

public readonly record struct Bounds2(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
}

public enum SectionKind { Round, Rectangle, Hexagon }
public enum RadiusBasis { Axis, Inner, Outer }

/// <summary>
/// A constant cross-section. For a rectangle the angle is measured from the in-plane normal to
/// the width direction, for a hexagon to a flat normal. A hexagon's Size is across flats.
/// </summary>
public sealed record Section(SectionKind Kind, double Size, double? Height = null, double? OrientationRadians = null)
{
    public static Section Round(double diameter) => new(SectionKind.Round, diameter);
    public static Section Rectangle(double width, double height, double orientationRadians) =>
        new(SectionKind.Rectangle, width, height, orientationRadians);
    public static Section Hexagon(double acrossFlats, double orientationRadians) =>
        new(SectionKind.Hexagon, acrossFlats, null, orientationRadians);
}

/// <summary>Template Parameters use mm and degrees. Placement angles use radians.</summary>
public sealed record TemplateRequest(
    string TemplateId,
    IReadOnlyDictionary<string, double> Parameters,
    Section Section,
    string Basis = "tangent",
    string? Variant = null,
    string Version = "1.0.0",
    Point2 Origin = default,
    double RotationRadians = 0,
    bool Mirror = false,
    bool Reverse = false);

public abstract record ChainElement(string Id, string? Label, bool Included);
public sealed record Straight(string Id, double Length, string? Label = null, bool Included = true)
    : ChainElement(Id, Label, Included);
public sealed record Arc(string Id, double Radius, double SweepRadians, RadiusBasis Basis = RadiusBasis.Axis,
    string? Label = null, bool Included = true) : ChainElement(Id, Label, Included);

/// <summary>Angles are radians. Mirror across the initial tangent before reversing traversal.</summary>
public sealed record ChainRequest(
    IReadOnlyList<ChainElement> Elements,
    Section Section,
    Point2 Origin = default,
    double HeadingRadians = 0,
    bool Mirror = false,
    bool Reverse = false,
    bool Closed = false);

/// <summary>Absolute join tolerances. Not a manufacturing tolerance or a rounding increment.</summary>
public sealed record Tolerances(double PositionMm = 1e-8, double AngleRadians = 1e-10);

/// <summary>Analytic primitive; center and radius are absent for a line. Sweep is directed.</summary>
public sealed record Segment(
    string Id, Point2 Start, Point2 End, double StartHeadingRadians, double EndHeadingRadians,
    double Length, Point2? Center, double? Radius, double SweepRadians,
    string? Label = null, bool Included = true)
{
    public bool IsArc => Center.HasValue;
}

// Immutable construction settings only: a round-trip must not depend on the caller's
// mutable parameter dictionary, nor on placement inferred from rounded coordinates.
internal sealed record ProjectionContext(Section Section, Point2 Origin, double RotationRadians,
    bool Mirror, bool Reverse, Tolerances Tolerances);

/// <summary>Geometry only, without allowances, stock or process compensation.</summary>
public sealed record GeometryModel(
    string? TemplateId,
    string? TemplateVersion,
    IReadOnlyList<Segment> Segments,
    IReadOnlyList<Segment> LeftBoundary,
    IReadOnlyList<Segment> RightBoundary,
    IReadOnlyList<Segment> EndCaps,
    Bounds2 AxisBounds,
    Bounds2 MaterialBounds,
    double HalfWidth,
    double StraightLength,
    double ArcLength,
    double Length,
    double IncludedLength,
    bool IsPartial,
    bool Closed)
{
    internal ProjectionContext? Projection { get; init; }
}

public sealed record GeometryDiagnostic(string Code, string Target, string Message, string Hint);

public sealed record GeometryOutcome(GeometryModel? Model, IReadOnlyList<GeometryDiagnostic> Diagnostics)
{
    public bool IsValid => Model is not null && Diagnostics.Count == 0;
}

public interface IGeometryBuilder
{
    GeometryOutcome Build(TemplateRequest request, Tolerances? tolerances = null);
    GeometryOutcome Build(ChainRequest request, Tolerances? tolerances = null);
}
