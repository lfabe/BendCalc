using System.Collections.Immutable;

namespace BendCalc.Calculations;

/// <summary>Right-handed coordinates (mm), azimuth from +X towards +Y (rad), constant round wire.</summary>
public abstract record WindingInput(double WireDiameterMm, double StartAngleRad);

public sealed record RingInput(double AxisRadiusMm, double WireDiameterMm, double StartAngleRad = 0)
    : WindingInput(WireDiameterMm, StartAngleRad);

/// <summary>Signed sweep strictly smaller than a full revolution. Radial cut faces, not spherical end caps.</summary>
public sealed record CircularArcInput(double AxisRadiusMm, double SweepRad, double WireDiameterMm,
    double StartAngleRad = 0) : WindingInput(WireDiameterMm, StartAngleRad);

/// <summary>r(s) = StartRadiusMm + RadialRateMmPerRad · s, azimuth = StartAngleRad + s, from s=0 to signed SweepRad.</summary>
public sealed record ArchimedeanInput(double StartRadiusMm, double RadialRateMmPerRad, double SweepRad,
    double WireDiameterMm, double StartAngleRad = 0, double AbsoluteToleranceMm = 1e-6, int MaxPanels = 65_536)
    : WindingInput(WireDiameterMm, StartAngleRad);

/// <summary>Pitch is the signed axial advance per positive turn; Turns may be fractional.</summary>
public sealed record HelixInput(double AxisDiameterMm, double PitchMm, double Turns,
    double WireDiameterMm, double StartAngleRad = 0, WindingEnds? Ends = null)
    : WindingInput(WireDiameterMm, StartAngleRad);

/// <summary>Independently supplied lengths outside the wound curve; no inferred end positions.</summary>
public sealed record WindingEnds(double StartStraightMm = 0, double EndStraightMm = 0,
    double StartTransitionMm = 0, double EndTransitionMm = 0);

/// <summary>Point on the winding axis in millimetres.</summary>
public readonly record struct WindingPoint(double X, double Y, double Z);

/// <summary>
/// Start, End, and Waypoints describe only the core curve. Sampling is for display, never
/// integration or collision tests. Null turn distances mean no distinct neighboring turns.
/// CenterlineMarginMm is the signed axis distance minus wire diameter, NOT a physical gap.
/// CriticalDiskRadiusMm is the minimum normal-disk contact radius for a finite circular helix.
/// EstimatedErrorMm includes an arithmetic estimate and, where applicable, Simpson truncation.
/// </summary>
public sealed record WindingResult(
    double CurveLengthMm, double StraightLengthMm, double TransitionLengthMm, double TotalLengthMm,
    double EndRadiusMm, double RiseMm, bool IsClosed, WindingPoint Start, WindingPoint End,
    ImmutableArray<WindingPoint> Waypoints, WindingEnds Ends, double EstimatedErrorMm, int IntegrationPanels,
    double MinimumCurvatureRadiusMm, double? MinimumTurnDistanceMm, double? ClosestParameterGapRad,
    double? CenterlineMarginMm, string ClearanceScope, double? CriticalDiskRadiusMm = null);
