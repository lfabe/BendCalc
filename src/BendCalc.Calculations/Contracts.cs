using System.Collections.Immutable;

namespace BendCalc.Calculations;

public enum CalculationStatus { Invalid, Partial, Geometric, Profiled }
public enum DiagnosticSeverity { Information, Warning, Error }
public enum ProfileStatus { Unspecified, Demonstration, User, Experimental, EnterpriseApproved }

/// <summary>Diagnostic observations are not usable as valid calculation outputs.</summary>
public sealed record CalculationDiagnostic(
    string Code, DiagnosticSeverity Severity, string Parameter, string Reason, string Correction,
    double? ObservedValue = null, string? Unit = null);

/// <summary>Offline method identity, dimensions, provenance, and applicability for reports.</summary>
public sealed record MethodCard(
    string Id, string Version, string Name, string Inputs, string Outputs, string Formula,
    string Applicability, string Source, string Verification, string ReferenceCase);

/// <summary>A failed calculation never includes a current value.</summary>
public sealed class CalculationOutcome<T> where T : class
{
    public MethodCard Method { get; }
    public CalculationStatus Status { get; }
    public T? Value { get; }
    public ImmutableArray<CalculationDiagnostic> Diagnostics { get; }

    internal static CalculationOutcome<T> Invalid(MethodCard method, CalculationDiagnostic error) =>
        new(method, CalculationStatus.Invalid, null, [error]);

    internal static CalculationOutcome<T> Geometric(MethodCard method, T value) =>
        new(method, CalculationStatus.Geometric, value, []);

    internal static CalculationOutcome<T> Profiled(MethodCard method, T value) =>
        new(method, CalculationStatus.Profiled, value, []);

    private CalculationOutcome(MethodCard method, CalculationStatus status, T? value,
        ImmutableArray<CalculationDiagnostic> diagnostics)
    {
        Method = method;
        Status = status;
        Value = value;
        Diagnostics = diagnostics;
    }
}

/// <summary>Recorded by the caller; a calculation never certifies or promotes the source.</summary>
public sealed record ProfileReference(
    string Id, string Version, string Source, string Author, DateOnly Date, ProfileStatus Status);

/// <summary>Exact local identifiers. Section includes the size/designation; orientation is explicit.</summary>
public sealed record BendConditions(
    string Material, string MaterialState, string Section, string Orientation, string Machine, string Tool, string Process);

public enum FlangeReference { Unspecified, OutsideVirtualApex, InsideVirtualApex, Tangencies }

/// <summary>Signed change of tangent in radians, not the included angle between flanges.</summary>
public sealed record SheetGeometry(
    double OutsideAMm, double OutsideBMm, double ThicknessMm, double InsideRadiusMm,
    double TurnRad, FlangeReference Reference);

/// <summary>One exact, signed bend condition and exactly one of K, BA or BD.</summary>
public sealed record SheetRule(
    ProfileReference Profile, BendConditions Conditions, double ThicknessMm, double InsideRadiusMm, double TurnRad,
    double? KFactor = null, double? BendAllowanceMm = null, double? BendDeductionMm = null);

public sealed record SheetBendInput(SheetGeometry Geometry, BendConditions Conditions, SheetRule Rule);

public sealed record SheetFlat(
    double SetbackMm, double StraightAMm, double StraightBMm, double BendAllowanceMm,
    double BendDeductionMm, double FlatLengthMm, SheetRule Rule);

public sealed record SheetCalibrationInput(
    SheetGeometry Geometry, double MeasuredLengthMm, bool ExcludesAllowances, double? LengthUncertaintyMm = null);

/// <summary>Sensitivity and uncertainty cover measured blank length alone, holding all other inputs fixed.</summary>
public sealed record SheetCalibration(
    double SetbackMm, double BendAllowanceMm, double BendDeductionMm, double EffectiveK,
    double KSensitivityPerMm, double? KUncertainty);

public sealed record RoundTubeInput(double NominalOuterDiameterMm, double WallThicknessMm, double CenterlineRadiusMm);

/// <summary>Pure geometry. Percent fields use 20 for 20%, not 0.2. No ovality is inferred.</summary>
public sealed record TubeEstimate(
    double RadiusToDiameter, double DiameterToThickness, double OuterElongationPercent,
    double EstimatedOuterWallMm, double EstimatedThinningPercent);

public sealed record DiameterMeasurement(string SectionId, double DiameterMm);
public sealed record OvalityInput(double NominalOuterDiameterMm, DiameterMeasurement? Maximum, DiameterMeasurement? Minimum);
public sealed record TubeOvality(double Percent);

public enum SpringbackRadiusBasis { Unspecified, Inside, Centerline }
public enum AngleConvention { Unspecified, TurnRadians, IncludedRadians, TurnDegrees }
public enum InterpolationRule { ExactOnly, PiecewiseLinear }

/// <summary>Same physical radius definition, material, section and process for samples and target.</summary>
public sealed record SpringbackScope(BendConditions Conditions, double RadiusMm, AngleConvention Convention, SpringbackRadiusBasis RadiusBasis);
public readonly record struct SpringbackPoint(double ReleasedRad, double LoadedRad);
public sealed record SpringbackProfile(
    ProfileReference Reference, SpringbackScope Scope, ImmutableArray<SpringbackPoint> Points,
    InterpolationRule Interpolation = InterpolationRule.ExactOnly);
public sealed record SpringbackInput(
    double TargetReleasedRad, SpringbackScope Scope, string ProfileId, string ProfileVersion, SpringbackProfile? Profile);

/// <summary>Signed compensation = loaded turn minus target released turn, in radians.</summary>
public sealed record SpringbackEstimate(
    double ReleasedRad, double LoadedRad, double CompensationRad, bool IsInterpolated,
    SpringbackPoint Lower, SpringbackPoint Upper, ProfileReference Profile);

