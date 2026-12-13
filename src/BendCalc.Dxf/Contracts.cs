using BendCalc.Geometry;

namespace BendCalc.Dxf;

public enum DxfUnit { Inches = 1, Feet = 2, Millimeters = 4, Centimeters = 5, Meters = 6 }
public enum DxfPathKind { Axis = 1, LeftBoundary, RightBoundary }

public readonly record struct DxfLine(Point2 Start, Point2 End);

public sealed record DxfDiagnostic(string Code, string Target, string Message, string Hint, bool IsError = true, int? Line = null);

/// <summary>One top-level DXF entity in ENTITIES. Classic VERTEX records belong to their POLYLINE.</summary>
public sealed record DxfEntity(string Id, string? Handle, string Kind, string Layer, bool ModelSpace,
    bool Supported, string? Issue, int Line, int SegmentCount, double? PlaneZ, bool Reflected)
{
    public bool DeclaredClosed { get; internal init; }
}

public sealed record DxfSelection(IReadOnlyList<string> EntityIds, Section Section,
    DxfPathKind Kind, bool Confirmed, DxfUnit? Units = null,
    IReadOnlyList<string>? ConfirmedOmissions = null, bool Reverse = false);

/// <summary>Directed source geometry, in mm and radians, after unit and OCS conversion.</summary>
public sealed record DxfTrace(string EntityId, string SegmentId, int Index, bool Reversed,
    Point2 StartMm, Point2 EndMm, double SweepRadians)
{
    public Point2? CenterMm { get; internal init; }
    public double? RadiusMm { get; internal init; }
    public double StartHeadingRadians { get; internal init; }
}

public sealed record DxfImportResult(GeometryModel? Model, IReadOnlyList<DxfDiagnostic> Diagnostics,
    DxfUnit? Units, double? PlaneZmm, IReadOnlyList<DxfTrace> Trace, string SourceSha256)
{
    public bool? Closed { get; internal init; }
    public bool IsValid => Model is not null && Diagnostics.All(d => !d.IsError);
    public bool IsPartial => Model?.IsPartial == true;
}

internal sealed record Edge(string EntityId, int Index, Point2 Start, Point2 End, double Heading,
    double Sweep = 0, double Radius = 0, Point2? Center = null, bool Reversed = false)
{
    internal string Id => EntityId + ":" + Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

internal sealed record Entry(DxfEntity Entity, IReadOnlyList<Edge> Edges);

/// <summary>Immutable inspection snapshot. No source file is opened or modified by this API.</summary>
public sealed class DxfDocument
{
    internal IReadOnlyList<Entry> Entries { get; }
    public IReadOnlyList<DxfEntity> Entities { get; }
    public IReadOnlyList<DxfDiagnostic> Diagnostics { get; }
    public string SourceSha256 { get; }
    public int? InsUnits { get; }
    public DxfUnit? Units { get; }
    public bool UnsupportedScale => InsUnits is >= 1 and <= 24 && Units is null;
    public bool IsReadable { get; }

    internal DxfDocument(string digest, int? units, List<Entry> entries, List<DxfDiagnostic> diagnostics, bool readable)
    {
        SourceSha256 = digest;
        InsUnits = units;
        Units = units is int code && Enum.IsDefined(typeof(DxfUnit), code) ? (DxfUnit)code : null;
        IsReadable = readable;
        Entries = entries.AsReadOnly();
        Entities = Array.AsReadOnly(entries.Select(e => e.Entity).ToArray());
        Diagnostics = diagnostics.AsReadOnly();
    }

    public IReadOnlyList<string> ModelIds(params string[] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var asked = layers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = Entities.Where(e => e.ModelSpace && asked.Contains(e.Layer)).ToArray();
        if (ids.Select(e => e.Layer).Distinct(StringComparer.OrdinalIgnoreCase).Count() != asked.Count)
            throw new ArgumentException("Выбранного слоя нет среди объектов пространства модели.", nameof(layers));
        return Array.AsReadOnly(ids.Select(e => e.Id).ToArray());
    }
}
