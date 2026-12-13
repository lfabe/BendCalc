namespace BendCalc.Geometry;

public enum CoordinateKind { Line = 1, Arc, Fillet }
public enum ArcBranch { CounterclockwiseMinor = 1, CounterclockwiseMajor, ClockwiseMinor, ClockwiseMajor }

/// <summary>
/// Resolved inputs only, in millimetres and radians. End of a Line immediately preceding
/// a Fillet is its virtual vertex; LengthMm always denotes actual tangent-to-tangent length.
/// </summary>
public sealed record CoordinateStep(string Id, CoordinateKind Kind, Point2? End = null,
    double? LengthMm = null, double? RadiusMm = null, double? SweepRadians = null,
    RadiusBasis Basis = RadiusBasis.Axis, ArcBranch? Branch = null, string? Label = null,
    bool Included = true);

/// <summary>Append the reflected image in reverse order, or reflect the entire path in place.</summary>
public sealed record SymmetryAxis(Point2 Origin, double HeadingRadians, bool AppendReversed = true);

/// <summary>Check a physical endpoint by stable ID after symmetry, before any final reversal.</summary>
public sealed record CoordinatePin(string Id, double? X = null, double? Y = null, bool AtStart = false,
    double? HeadingRadians = null);

public sealed record CoordinateRequest(IReadOnlyList<CoordinateStep> Steps, Section Section,
    Point2 Origin, double? HeadingRadians = null, SymmetryAxis? Symmetry = null,
    bool Reverse = false, bool Closed = false, IReadOnlyList<CoordinatePin>? Pins = null);
