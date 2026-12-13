using System.Globalization;
using static BendCalc.Geometry.GeometryRules;

namespace BendCalc.Geometry;

public enum CoordinateDimension { Length = 1, Angle, Scalar }

public enum CoordinateField
{
    OriginX = 1, OriginY, Heading, SectionSize, SectionHeight, SectionOrientation,
    SymmetryX, SymmetryY, SymmetryHeading, EndX, EndY, Length, Radius, Sweep, PinX, PinY, PinHeading
}

/// <summary>Expressions are opaque F-05 source text. Geometry never interprets strings as code.</summary>
public sealed record CoordinateParameter(string Name, CoordinateDimension Dimension, string Expression,
    double? Minimum = null, double? Maximum = null);

/// <summary>Only successful F-05 values are admissible, in mm, radians or dimensionless form.</summary>
public sealed record CoordinateValue(string Name, CoordinateDimension Dimension, double Magnitude);

public sealed record CoordinateBinding(string Name, CoordinateField Field, string? StepId = null, bool AtStart = false);

/// <summary>Serializable definition, not a cached calculation. Open the exact snapshot in a saved project.</summary>
public sealed record CoordinateTemplateSnapshot(Guid Id, int Version, string Name, CoordinateRequest Example,
    IReadOnlyList<CoordinateParameter> Parameters, IReadOnlyList<CoordinateBinding> Bindings, int SchemaVersion = 1);

public sealed record CoordinatePublication(CoordinateTemplate? Template, IReadOnlyList<GeometryDiagnostic> Diagnostics)
{
    public bool IsValid => Template is not null && Diagnostics.Count == 0;
}

/// <summary>
/// One immutable local template revision. Application resolves the expressions for each row;
/// this layer validates units, binding targets, limits and geometry using only typed inputs.
/// </summary>
public sealed class CoordinateTemplate
{
    public const int CurrentSchema = 1;
    public CoordinateTemplateSnapshot Snapshot { get; }
    public GeometryModel Example { get; }

    private CoordinateTemplate(CoordinateTemplateSnapshot snapshot, GeometryModel example)
    {
        Snapshot = snapshot;
        Example = example;
    }

    public static CoordinatePublication Open(CoordinateTemplateSnapshot snapshot, IReadOnlyList<CoordinateValue> sample)
    {
        try
        {
            var frozen = Freeze(snapshot);
            var example = Evaluate(frozen, sample, true);
            return example.Model is not null
                ? new(new CoordinateTemplate(frozen, example.Model), [])
                : new(null, example.Diagnostics);
        }
        catch (GeometryFault fault) { return new(null, [fault.Diagnostic]); }
    }

    public CoordinatePublication Revise(CoordinateTemplateSnapshot next, IReadOnlyList<CoordinateValue> sample)
    {
        if (next is null || next.Id != Snapshot.Id || Snapshot.Version == int.MaxValue ||
            next.Version != Snapshot.Version + 1)
            return new(null, [new("BC-004", "version", "Нужен тот же ID шаблона и следующая версия.",
                "Создайте новую редакцию, сохранив прежнюю для открытых проектов.")]);
        return Open(next, sample);
    }

    public GeometryOutcome Solve(IReadOnlyList<CoordinateValue> resolved)
    {
        try { return Evaluate(Snapshot, resolved, false); }
        catch (GeometryFault fault) { return new(null, [fault.Diagnostic]); }
    }

    private static GeometryOutcome Evaluate(CoordinateTemplateSnapshot definition,
        IReadOnlyList<CoordinateValue> resolved, bool checkExample)
    {
        var updated = new CoordinateBindings(definition, resolved, checkExample).Apply();
        var result = CoordinateSolver.Solve(updated);
        if (result.Model is not { } model) return result;
        return new(model with
        {
            TemplateId = "LOCAL:" + definition.Id.ToString("N"),
            TemplateVersion = definition.Version.ToString(CultureInfo.InvariantCulture)
        }, []);
    }

    private static CoordinateTemplateSnapshot Freeze(CoordinateTemplateSnapshot source)
    {
        if (source is null) throw Missing("template");
        if (source.SchemaVersion != CurrentSchema)
            throw new GeometryFault("BC-016", "schemaVersion", "Неизвестная схема пользовательского шаблона.",
                "Оставьте снимок архивным. Для пересчёта нужен совместимый формат.");
        if (source.Id == Guid.Empty || source.Version < 1 || string.IsNullOrWhiteSpace(source.Name)
            || source.Name.Length > 256) throw Basis("template");
        if (source.Parameters is null || source.Parameters.Count is < 1 or > 512)
            throw Basis("parameters");
        if (source.Bindings is null || source.Bindings.Count is < 1 or > 16_384)
            throw Basis("bindings");
        if (source.Example is not { Steps: { } steps } example || steps.Count is < 1 or > GeometryBuilder.MaxElements
            || example.Pins?.Count > 2 * GeometryBuilder.MaxElements) throw Basis("example");

        var frozen = source with
        {
            Example = example with
            {
                Steps = Array.AsReadOnly(steps.ToArray()),
                Pins = example.Pins is null ? null : Array.AsReadOnly(example.Pins.ToArray())
            },
            Parameters = Array.AsReadOnly(source.Parameters.ToArray()),
            Bindings = Array.AsReadOnly(source.Bindings.ToArray())
        };
        var checkedExample = CoordinateSolver.Solve(frozen.Example);
        if (!checkedExample.IsValid)
        {
            var d = checkedExample.Diagnostics[0];
            throw new GeometryFault(d.Code, d.Target, d.Message, d.Hint);
        }
        return frozen;
    }
}
