namespace BendCalc.Geometry;

/// <summary>Apply one typed row atomically to a copy of the published shape.</summary>
internal sealed class CoordinateBindings
{
    private readonly CoordinateTemplateSnapshot snapshot;
    private readonly CoordinateStep[] steps;
    private readonly CoordinatePin[] pins;
    private readonly bool checkExample;
    private readonly Dictionary<string, int> stepIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, bool, CoordinateField), int> pinIndex = [];
    private readonly Dictionary<string, CoordinateValue> values = new(StringComparer.Ordinal);
    private static readonly Tolerances T = new();

    internal CoordinateBindings(CoordinateTemplateSnapshot definition, IReadOnlyList<CoordinateValue> resolved,
        bool checkExample)
    {
        snapshot = definition;
        this.checkExample = checkExample;
        steps = definition.Example.Steps.ToArray();
        pins = definition.Example.Pins?.ToArray() ?? [];
        for (int i = 0; i < steps.Length; i++) stepIndex.Add(steps[i].Id, i);
        for (int i = 0; i < pins.Length; i++)
        {
            var p = pins[i];
            if (p.X.HasValue) Index(CoordinateField.PinX);
            if (p.Y.HasValue) Index(CoordinateField.PinY);
            if (p.HeadingRadians.HasValue) Index(CoordinateField.PinHeading);

            void Index(CoordinateField field)
            {
                if (!pinIndex.TryAdd((p.Id, p.AtStart, field), i)) throw InvalidTarget(p.Id);
            }
        }

        if (resolved is null || resolved.Count != definition.Parameters.Count) throw InvalidValue("parameters");
        foreach (var v in resolved)
        {
            if (v is null || string.IsNullOrWhiteSpace(v.Name) || !Enum.IsDefined(v.Dimension)
                || !double.IsFinite(v.Magnitude) || !values.TryAdd(v.Name, v))
                throw InvalidValue(v?.Name);
        }
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in definition.Parameters)
        {
            if (p is null || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 64 || !visited.Add(p.Name)
                || !(char.IsLetter(p.Name[0]) || p.Name[0] == '_') ||
                p.Name.Any(c => !(char.IsLetterOrDigit(c) || c == '_'))
                || string.IsNullOrWhiteSpace(p.Expression) || p.Expression.Length > 512
                || !values.TryGetValue(p.Name, out var v) || p.Dimension != v.Dimension
                || p.Minimum is double min && (!double.IsFinite(min) || v.Magnitude < min)
                || p.Maximum is double max && (!double.IsFinite(max) || v.Magnitude > max))
                throw InvalidValue(p?.Name);
        }
    }

    internal CoordinateRequest Apply()
    {
        var request = snapshot.Example;
        var used = new HashSet<(string?, bool, CoordinateField)>();
        foreach (var b in snapshot.Bindings)
        {
            if (b is null || !Enum.IsDefined(b.Field) || !used.Add((b.StepId, b.AtStart, b.Field)))
                throw InvalidTarget(b?.StepId);
            if (string.IsNullOrWhiteSpace(b.Name) || !values.TryGetValue(b.Name, out var value))
                throw InvalidValue(b.Name);
            bool angle = b.Field is CoordinateField.Heading or CoordinateField.SectionOrientation
                or CoordinateField.SymmetryHeading or CoordinateField.Sweep or CoordinateField.PinHeading;
            if (value.Dimension != (angle ? CoordinateDimension.Angle : CoordinateDimension.Length))
                throw InvalidValue(b.Name);

            double Write(double? previous)
            {
                if (!previous.HasValue) throw InvalidTarget(b.StepId ?? b.Name);
                if (checkExample && Math.Abs(previous.Value - value.Magnitude) >
                    (angle ? T.AngleRadians : T.PositionMm))
                    throw new GeometryFault("BC-004", b.Name, "Образец не совпадает со значением параметра.",
                        "Сверьте формулу, размерную базу и исходные значения образца.");
                return value.Magnitude;
            }

            if (b.Field is CoordinateField.PinX or CoordinateField.PinY or CoordinateField.PinHeading)
            {
                if (b.StepId is null || !pinIndex.TryGetValue((b.StepId, b.AtStart, b.Field), out int index))
                    throw InvalidTarget(b.StepId);
                var pin = pins[index];
                pins[index] = b.Field switch
                {
                    CoordinateField.PinX => pin with { X = Write(pin.X) },
                    CoordinateField.PinY => pin with { Y = Write(pin.Y) },
                    _ => pin with { HeadingRadians = Write(pin.HeadingRadians) }
                };
                continue;
            }
            if (b.AtStart) throw InvalidTarget(b.StepId);
            if (b.Field is CoordinateField.EndX or CoordinateField.EndY or CoordinateField.Length or
                CoordinateField.Radius or CoordinateField.Sweep)
            {
                if (b.StepId is null || !stepIndex.TryGetValue(b.StepId, out int index)) throw InvalidTarget(b.StepId);
                var s = steps[index];
                steps[index] = b.Field switch
                {
                    CoordinateField.EndX when s.End is Point2 p => s with { End = p with { X = Write(p.X) } },
                    CoordinateField.EndY when s.End is Point2 p => s with { End = p with { Y = Write(p.Y) } },
                    CoordinateField.Length => s with { LengthMm = Write(s.LengthMm) },
                    CoordinateField.Radius => s with { RadiusMm = Write(s.RadiusMm) },
                    CoordinateField.Sweep => s with { SweepRadians = Write(s.SweepRadians) },
                    _ => throw InvalidTarget(b.StepId)
                };
                continue;
            }
            if (b.StepId is not null) throw InvalidTarget(b.StepId);
            var origin = request.Origin;
            var section = request.Section;
            var axis = request.Symmetry;
            request = b.Field switch
            {
                CoordinateField.OriginX => request with { Origin = origin with { X = Write(origin.X) } },
                CoordinateField.OriginY => request with { Origin = origin with { Y = Write(origin.Y) } },
                CoordinateField.Heading => request with { HeadingRadians = Write(request.HeadingRadians) },
                CoordinateField.SectionSize => request with { Section = section with { Size = Write(section.Size) } },
                CoordinateField.SectionHeight => request with { Section = section with { Height = Write(section.Height) } },
                CoordinateField.SectionOrientation => request with
                {
                    Section = section with { OrientationRadians = Write(section.OrientationRadians) }
                },
                CoordinateField.SymmetryX when axis is not null => request with
                {
                    Symmetry = axis with { Origin = axis.Origin with { X = Write(axis.Origin.X) } }
                },
                CoordinateField.SymmetryY when axis is not null => request with
                {
                    Symmetry = axis with { Origin = axis.Origin with { Y = Write(axis.Origin.Y) } }
                },
                CoordinateField.SymmetryHeading when axis is not null => request with
                {
                    Symmetry = axis with { HeadingRadians = Write(axis.HeadingRadians) }
                },
                _ => throw InvalidTarget(b.Name)
            };
        }
        return request with { Steps = steps, Pins = pins };
    }

    private static GeometryFault InvalidTarget(string? name) => new("BC-004",
        string.IsNullOrWhiteSpace(name) ? "bindings" : name,
        "Привязка отсутствует, неоднозначна или не соответствует образцу.",
        "Проверьте ID звена, поле и сторону привязки. Привязка к индексу не выполняется.");

    private static GeometryFault InvalidValue(string? name) => new("BC-009",
        string.IsNullOrWhiteSpace(name) ? "parameters" : name,
        "Не получено единственное допустимое значение нужной размерности.",
        "Проверьте имена, единицы, диапазоны и зависимости выражений до построения.");
}
