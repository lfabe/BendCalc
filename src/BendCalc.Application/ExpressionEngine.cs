using System.Collections.ObjectModel;

namespace BendCalc.Application;

public readonly record struct UnitDimension(int Millimetres, int Kilograms, int Radians)
{
    public static UnitDimension Scalar => default;
    public static UnitDimension Length => new(1, 0, 0);
    public static UnitDimension Mass => new(0, 1, 0);
    public static UnitDimension Angle => new(0, 0, 1);
    internal bool IsBounded => Millimetres is >= -8 and <= 8 && Kilograms is >= -8 and <= 8 && Radians is >= -8 and <= 8;
    internal UnitDimension Multiply(UnitDimension b, int sign) =>
        new(Millimetres + sign * b.Millimetres, Kilograms + sign * b.Kilograms, Radians + sign * b.Radians);
}
public readonly record struct DimensionalValue(double Magnitude, UnitDimension Dimension);
public sealed record ExpressionField(string Name, string Expression, UnitDimension ExpectedDimension);
public sealed record ExpressionDiagnostic(string Code, string Field, string Message);
public sealed record ExpressionEvaluation(IReadOnlyDictionary<string, DimensionalValue> Values, IReadOnlyList<ExpressionDiagnostic> Diagnostics)
{
    public bool Success => Diagnostics.Count == 0;
}

/// <summary>Deterministic, bounded expression evaluation; no reflection, network, macros or file I/O.</summary>
public sealed class ExpressionEngine
{
    public const int MaxFieldsPerLayer = 512;
    public const int MaxExpressionChars = 512;
    public const double MaxMagnitude = 1e12;
    private const int MaxDependencyDepth = 32;
    private const int MaxCombinedNesting = 64;

    public ExpressionEvaluation Evaluate(IReadOnlyList<ExpressionField> common, IReadOnlyList<ExpressionField> overrides)
    {
        ArgumentNullException.ThrowIfNull(common);
        ArgumentNullException.ThrowIfNull(overrides);
        var values = new Dictionary<string, DimensionalValue>(StringComparer.Ordinal);
        var exactValues = new Dictionary<string, ExactValue>(StringComparer.Ordinal);
        var diagnostics = new List<ExpressionDiagnostic>();
        var fields = new Dictionary<string, ExpressionField>(StringComparer.Ordinal);
        var failed = new Dictionary<string, string>(StringComparer.Ordinal);
        var stackHeights = new Dictionary<string, int>(StringComparer.Ordinal);
        var heights = new Dictionary<string, int>(StringComparer.Ordinal);
        var reached = new HashSet<string>(StringComparer.Ordinal);
        if (common.Count > MaxFieldsPerLayer || overrides.Count > MaxFieldsPerLayer)
        {
            diagnostics.Add(new("BC-009", "", "Превышено допустимое число параметров."));
            return new(new ReadOnlyDictionary<string, DimensionalValue>(values), diagnostics.AsReadOnly());
        }

        void Reject(string name, string reason)
        {
            if (failed.TryAdd(name, reason)) diagnostics.Add(new("BC-009", name, reason));
        }
        void Import(IReadOnlyList<ExpressionField> layer, bool row)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in layer)
            {
                if (field is null || !ValidName(field.Name))
                {
                    Reject(field?.Name ?? "", "Недопустимое имя параметра.");
                    continue;
                }
                if (!seen.Add(field.Name)) { Reject(field.Name, "Имя параметра повторяется в одном наборе."); continue; }
                if (!field.ExpectedDimension.IsBounded) { Reject(field.Name, "Не поддерживается размерность параметра."); continue; }
                if (row && fields.TryGetValue(field.Name, out var prior) && prior.ExpectedDimension != field.ExpectedDimension)
                { Reject(field.Name, "Исполнение не может менять размерность общего параметра."); continue; }
                fields[field.Name] = field;
            }
        }

        ExactValue Resolve(string name, int depth, int outerNesting)
        {
            if (exactValues.TryGetValue(name, out var existing)) return existing;
            if (failed.TryGetValue(name, out var known)) throw new ExpressionError($"Параметр {name} недоступен: {Short(known)}");
            if (!fields.TryGetValue(name, out var field)) throw new ExpressionError($"Неизвестный параметр {name}.");
            if (depth >= MaxDependencyDepth || outerNesting >= MaxCombinedNesting) throw new DependencyTraversalLimit();
            if (!reached.Add(name)) throw new ExpressionError($"Циклическая зависимость от {name}.");
            try
            {
                if (string.IsNullOrWhiteSpace(field.Expression) || field.Expression.Length > MaxExpressionChars)
                    throw new ExpressionError("Выражение отсутствует или слишком длинное.");
                var height = 1;
                var stackHeight = 0;
                var parser = new Parser(field.Expression, (id, tokenNesting) =>
                {
                    var referenced = Resolve(id, depth + 1, outerNesting + tokenNesting);
                    height = Math.Max(height, heights[id] + 1);
                    stackHeight = Math.Max(stackHeight, tokenNesting + stackHeights[id]);
                    return referenced;
                }, outerNesting);
                var value = parser.Read();
                stackHeight = Math.Max(stackHeight, parser.MaxNesting);
                if (height > MaxDependencyDepth || stackHeight > MaxCombinedNesting)
                    throw new ExpressionError("Слишком глубокая комбинация выражений и зависимостей.");
                if (value.Dimension != field.ExpectedDimension) throw new ExpressionError("Размерность выражения не соответствует полю.");
                var output = value.Magnitude.ToCheckedDouble();
                heights.Add(name, height);
                stackHeights.Add(name, stackHeight);
                exactValues.Add(name, value);
                values.Add(name, new DimensionalValue(output, value.Dimension));
                return value;
            }
            catch (ExpressionError ex)
            {
                Reject(name, Short(ex.Message));
                throw;
            }
            finally { reached.Remove(name); }
        }

        Import(common, false);
        Import(overrides, true);
        foreach (var name in fields.Keys.Order(StringComparer.Ordinal))
        {
            try { Resolve(name, 0, 0); }
            catch (ExpressionError) { }
            catch (DependencyTraversalLimit) { Reject(name, "Слишком глубокая комбинация выражений и зависимостей."); }
        }
        return new(new ReadOnlyDictionary<string, DimensionalValue>(values), diagnostics.AsReadOnly());
    }

    private static string Short(string text) => text.Length <= 160 ? text : text[..157] + "...";
    private static bool IdentifierStart(char c) => char.IsLetter(c) || c == '_';
    private static bool IdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';
    private static bool ValidName(string? name) => name is { Length: > 0 and <= 64 } &&
        IdentifierStart(name[0]) && name.All(IdentifierPart);
    private sealed class DependencyTraversalLimit : Exception;
    private readonly record struct ExactValue(ExactNumber Magnitude, UnitDimension Dimension);

    private sealed class Parser(string text, Func<string, int, ExactValue> lookup, int outerNesting)
    {
        private int _at;
        private int _depth;
        public int MaxNesting { get; private set; }
        private char Peek { get { while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++; return _at < text.Length ? text[_at] : '\0'; } }
        private bool Take(char c) { if (Peek != c || _at >= text.Length) return false; _at++; return true; }
        public ExactValue Read()
        {
            var value = Sum();
            _ = Peek;
            if (_at != text.Length) throw new ExpressionError("Лишние символы в выражении.");
            return value;
        }
        private ExactValue Sum()
        {
            var value = Product();
            while (true)
            {
                var next = Peek;
                if (next is not ('+' or '-')) return value;
                _at++;
                var other = Product();
                if (value.Dimension != other.Dimension) throw new ExpressionError("Складывать и вычитать можно только одинаковые размерности.");
                value = Valid(value.Magnitude.Add(next == '+' ? other.Magnitude : other.Magnitude.Negate()), value.Dimension);
            }
        }
        private ExactValue Product()
        {
            var value = Factor();
            while (true)
            {
                var next = Peek;
                if (next is not ('*' or '/')) return value;
                _at++;
                var other = Factor();
                var product = next == '*' ? value.Magnitude.Multiply(other.Magnitude) : value.Magnitude.Divide(other.Magnitude);
                value = Valid(product, value.Dimension.Multiply(other.Dimension, next == '*' ? 1 : -1));
            }
        }
        private ExactValue Factor()
        {
            if (++_depth > 32) throw new ExpressionError("Слишком вложенное выражение.");
            if (outerNesting + _depth > MaxCombinedNesting) throw new DependencyTraversalLimit();
            MaxNesting = Math.Max(MaxNesting, _depth);
            try
            {
                if (Take('+')) return Factor();
                if (Take('-')) { var v = Factor(); return v with { Magnitude = v.Magnitude.Negate() }; }
                if (Take('('))
                {
                    var v = Sum();
                    if (!Take(')')) throw new ExpressionError("Не хватает закрывающей скобки.");
                    return v;
                }
                var c = Peek;
                if (IdentifierStart(c)) return lookup(Identifier(), _depth);
                if (char.IsAsciiDigit(c) || c is '.' or ',') return Number();
                throw new ExpressionError("Ожидался параметр, число или скобка.");
            }
            finally { _depth--; }
        }
        private string Identifier()
        {
            var start = _at++;
            while (_at < text.Length && IdentifierPart(text[_at])) _at++;
            return text[start.._at];
        }
        private ExactValue Number()
        {
            var start = _at;
            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] is '.' or ',')) _at++;
            if (_at < text.Length && text[_at] is 'e' or 'E')
            {
                _at++;
                if (_at < text.Length && text[_at] is '+' or '-') _at++;
                while (_at < text.Length && char.IsAsciiDigit(text[_at])) _at++;
            }
            var value = ExactNumber.Parse(text[start.._at].Replace(',', '.')).Bound();
            if (Peek == '°') { _at++; return Scale(value, Degrees, UnitDimension.Angle); }
            if (!IdentifierStart(Peek)) return Valid(value, UnitDimension.Scalar);
            var name = Identifier();
            var (scale, dimension) = name switch
            {
                "mm" or "мм" => (ExactNumber.Integer(1), UnitDimension.Length),
                "cm" or "см" => (ExactNumber.Integer(10), UnitDimension.Length),
                "m" or "м" => (ExactNumber.Integer(1000), UnitDimension.Length),
                "in" => (ExactNumber.Parse("25.4"), UnitDimension.Length),
                "kg" or "кг" => (ExactNumber.Integer(1), UnitDimension.Mass),
                "g" or "г" => (ExactNumber.Parse("0.001"), UnitDimension.Mass),
                "rad" or "рад" => (ExactNumber.Integer(1), UnitDimension.Angle),
                "deg" or "град" => (Degrees, UnitDimension.Angle),
                _ => throw new ExpressionError($"Неизвестная единица {name}.")
            };
            return Scale(value, scale, dimension);
        }
        private static readonly ExactNumber Degrees = ExactNumber.Parse("0.017453292519943295769236907684886");
        private static ExactValue Scale(ExactNumber value, ExactNumber scale, UnitDimension dimension) =>
            Valid(value.Multiply(scale), dimension);
        private static ExactValue Valid(ExactNumber value, UnitDimension dimension)
        {
            if (!dimension.IsBounded) throw new ExpressionError("Недопустимая размерность.");
            return new(value.Bound(), dimension);
        }
    }
}
