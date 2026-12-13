using System.Collections.Immutable;
using BendCalc.Geometry;

namespace BendCalc.Calculations;

/// <summary>
/// Tangencies: actual straight, ending at the physical end on either terminal side.
/// OutsideVirtualApex: projected distance along the straight, not a diagonal across the sheet.
/// Set AllowZeroStraight only for a deliberately specified tangency at a cut or adjoining bend.
/// </summary>
public sealed record SheetLeg(string Id, double LengthMm, FlangeReference Reference, bool AllowZeroStraight = false);

/// <summary>
/// One signed change of tangent, in radians. Exactly one rule or table.
/// An operation can use a different machine, tool or process, not a different sheet.
/// </summary>
public sealed record SheetFold(
    string Id, double InsideRadiusMm, double TurnRad, SheetRule? Rule = null,
    SheetTableSelection? Table = null, BendConditions? Conditions = null);

public enum SheetTableQuantity { Unspecified, KFactor, BendAllowance, BendDeduction }

/// <summary>Value is a dimensionless K or a BA/BD in mm, as selected for the whole table.</summary>
public readonly record struct SheetTablePoint(double TurnRad, double Value);

public sealed record SheetBendTable(
    ProfileReference Reference, BendConditions Conditions, double ThicknessMm, double InsideRadiusMm,
    AngleConvention Convention, SheetTableQuantity Quantity, ImmutableArray<SheetTablePoint> Points,
    InterpolationRule Interpolation = InterpolationRule.ExactOnly);

public sealed record SheetTableSelection(string ProfileId, string ProfileVersion, SheetBendTable Profile);

/// <summary>The original snapshot is never modified or silently replaced with an interpolated row.</summary>
public sealed record SheetTableEvidence(
    MethodCard Method, SheetBendTable Profile, SheetTablePoint Lower, SheetTablePoint Upper,
    double Value, bool IsInterpolated);

/// <summary>n signed folds and n+1 legs. Conditions.Material denotes the density record ID, if used.</summary>
public sealed record SheetStripInput(
    double ThicknessMm, BendConditions Conditions, ImmutableArray<SheetLeg> Legs, ImmutableArray<SheetFold> Folds,
    double? WidthMm = null, DensityRecord? Density = null);

/// <summary>Only subtract the indicated adjacent setbacks, never a setback at a cut end.</summary>
public sealed record SheetStraight(
    string Id, double LengthMm, FlangeReference Reference, double StartSetbackMm, double EndSetbackMm,
    double StraightMm, double StartMm, double EndMm);

/// <summary>Flat X stations and formed outer surface points. Rule is resolved, not an inferred K.</summary>
public sealed record SheetZone(
    string Id, double InsideRadiusMm, double TurnRad, double SetbackMm, double BendAllowanceMm,
    double BendDeductionMm, double StartMm, double CenterMm, double EndMm,
    Point2 OuterTangentIn, Point2 OuterVirtualApex, Point2 OuterTangentOut, SheetRule Rule,
    MethodCard Method, SheetTableEvidence? Evidence);

/// <summary>
/// Formed traces the mid-thickness plane and both actual boundaries. Flat length excludes stock allowances.
/// Area is the flat rectangle in mm², not a section or a sum of all external surfaces.
/// Independent mass diagnostics never turn a missing mass into zero or erase a valid development.
/// </summary>
public sealed record SheetStripResult(
    double ThicknessMm, double FlatLengthMm, double? WidthMm, double? AreaMm2, double? MassKg,
    ImmutableArray<SheetStraight> Legs, ImmutableArray<SheetZone> Zones, GeometryModel Formed,
    DensityRecord? Density, ImmutableArray<CalculationDiagnostic> MassDiagnostics);

