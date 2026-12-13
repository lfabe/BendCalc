using System.Collections.Immutable;

namespace BendCalc.Calculations;

public enum MaterialDataKind { Unspecified, Published, User, Demonstration }
public enum MassSectionKind { Unspecified, Round, Square, Rectangle, Hexagon, RoundTube, Profile }
public enum BlankCorrectionState { NotSpecified, Additive, IncludedInMethod }
public enum MassBasis { Unavailable, DensityAndArea, LinearWeight }

/// <summary>Size is diameter, square side, rectangular width or across-flats width, never across corners.</summary>
public sealed record MassSection(
    MassSectionKind Kind, double? SizeMm = null, double? HeightMm = null, double? WallMm = null,
    string? Designation = null, double? ActualAreaMm2 = null, string? AreaSource = null, string? AreaVersion = null)
{
    public static MassSection Round(double diameterMm) => new(MassSectionKind.Round, diameterMm);
    public static MassSection Square(double sideMm) => new(MassSectionKind.Square, sideMm);
    public static MassSection Rectangle(double widthMm, double heightMm) => new(MassSectionKind.Rectangle, widthMm, heightMm);
    public static MassSection Hexagon(double acrossFlatsMm) => new(MassSectionKind.Hexagon, acrossFlatsMm);
    public static MassSection Tube(double diameterMm, double wallMm) => new(MassSectionKind.RoundTube, diameterMm, WallMm: wallMm);
    public static MassSection Profile(string designation, double? areaMm2 = null,
        string? areaSource = null, string? areaVersion = null) =>
        new(MassSectionKind.Profile, Designation: designation, ActualAreaMm2: areaMm2,
            AreaSource: areaSource, AreaVersion: areaVersion);
}

public sealed record DensityRecord(
    string Id, string Designation, string State, double DensityKgPerM3,
    string Source, string Version, string Comment, MaterialDataKind Kind)
{
    public string Unit => "кг/м³";
}

public sealed record LinearWeightRecord(
    string Id, string Designation, string State, MassSection Section, double LinearWeightKgPerM,
    string Source, string Version, string Comment, MaterialDataKind Kind)
{
    public string Unit => "кг/м";
}

/// <summary>Id identifies the physical effect; LengthMm is signed and never zero.</summary>
public sealed record BlankAllowance(string Id, string Purpose, double LengthMm, string Basis, string Operation)
{
    public string Unit => "мм";
}

/// <summary>One explicit correction to this calculation; zero is meaningful. EffectId defaults to the profile ID.</summary>
public sealed record BlankCorrection(
    double LengthMm, string Basis, string Operation, ProfileReference Profile, string? EffectId = null)
{
    public string Unit => "мм";
}

/// <summary>
/// GeometricLengthMm is the complete unrounded path. PartialLengthMm explicitly selects a subset.
/// Select density or documented linear mass, never both. Optional material ID/state constrain the selected record.
/// </summary>
public sealed record BlankInput(
    double GeometricLengthMm, MassSection Section, ImmutableArray<BlankAllowance> Allowances,
    DensityRecord? Density = null, LinearWeightRecord? LinearWeight = null, BlankCorrection? Correction = null,
    double? PartialLengthMm = null, bool CorrectionAlreadyIncluded = false,
    string? MaterialId = null, string? MaterialState = null);

/// <summary>
/// Status qualifies the blank. An independent mass failure does not invalidate length; an invalid
/// allowance does not erase separate geometry. Null is unavailable, never a synthetic zero.
/// </summary>
public sealed record BlankResult(
    MethodCard Method, CalculationStatus Status, ImmutableArray<CalculationDiagnostic> Diagnostics,
    double? GeometricLengthMm, double? IncludedLengthMm, double? AllowanceTotalMm, double? TechnicalCorrectionMm,
    double? BlankLengthMm, double? SectionAreaMm2, double? ProductMassKg, double? BlankMassKg,
    BlankCorrectionState CorrectionState, MassBasis MassBasis, ImmutableArray<BlankAllowance> Allowances,
    BlankCorrection? Correction, DensityRecord? Density, LinearWeightRecord? LinearWeight);
