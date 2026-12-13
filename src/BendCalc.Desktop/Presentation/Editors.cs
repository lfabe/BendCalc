using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using BendCalc.Geometry;

namespace BendCalc.Desktop.Presentation;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record Choice(string Key, string Name);

public sealed class Field(
    string key, string title, string unit, Func<string> get, Action<string> set,
    IReadOnlyList<Choice>? choices = null, Action<string>? select = null, int limit = 64,
    bool multiline = false, IReadOnlyList<Choice>? options = null) : Observable
{
    public string Key => key;
    internal void Refresh() => Changed(nameof(Text));
    public string Label => title;
    public string Unit => unit;
    public int Limit => limit;
    public bool Multiline => multiline;
    public string AccessibleName => string.IsNullOrEmpty(Unit) ? title : $"{title}, {Unit}";
    public string Text
    {
        get => get();
        set
        {
            if (value is null || value == get()) return;
            set(value);
            Changed();
        }
    }
    public IReadOnlyList<Choice> Choices { get; } = choices ?? [];
    public bool CanChoose => Choices.Count > 1;
    // Alias picker changes the field key. A closed option list changes only its value.
    public IReadOnlyList<Choice> Options { get; } = options ?? [];
    public bool HasOptions => Options.Count > 0;
    public string Choice
    {
        get => Key;
        set
        {
            if (value is not null && value != Key && Choices.Any(c => c.Key == value)) select?.Invoke(value);
        }
    }
}

public sealed record LayoutChoice(TemplateLayout Layout)
{
    public string Basis => Layout.Basis;
    public string? Variant => Layout.Variant;
    public string Name => (Basis, Variant) switch
    {
        (_, "arcOnly") => "Только дуга",
        (_, "equalLegs") => "Дуга с равными ножками",
        ("axisVertex", _) => "До виртуальных вершин оси",
        ("outer", _) => "По наружной поверхности",
        ("axis", _) => "Между осями",
        ("inner", _) => "Внутренний просвет",
        _ => "По точкам касания"
    };
    public string Hint => (Basis, Variant) switch
    {
        (_, "arcOnly") => "Открытый разворот 180° без прямых.",
        (_, "equalLegs") => "Высота от торца до касания. Обе ножки равны.",
        ("axisVertex", _) => "Размеры до пересечений продолженных осей. Отступы вычитает ядро.",
        ("outer", _) => "Высоты от нижней наружной поверхности до торцов или верха отгибов.",
        ("axis", _) => "Ширина между осями ножек, высота от оси перемычки до торцов.",
        ("inner", _) => "Ширина между внутренними поверхностями, высота до торцов.",
        _ => "Прямые от торца до касания или между касаниями. Без припусков."
    };
}

internal sealed record LinkDraft(string Id, string Label, string Size, string? Sweep, RadiusBasis Basis, bool Included);

internal sealed record PartDraft(string? Id, string Version, string Basis, string? Variant,
    ImmutableDictionary<string, string> Parameters, ImmutableDictionary<string, string> Placement,
    SectionKind Section, bool Mirror, bool Reverse, bool Closed, ImmutableArray<LinkDraft> Links, DxfOrigin? Source = null)
{
    internal static PartDraft New(TemplateInfo form) => new(form.Id, form.Version, form.Layouts[0].Basis,
        form.Layouts[0].Variant, form.Defaults.ToImmutableDictionary(x => x.Key, x => Numbers.Raw(x.Value)),
        new Dictionary<string, string>
        {
            ["size"] = "6", ["height"] = "", ["orientation"] = "",
            ["x"] = "0", ["y"] = "0", ["heading"] = "0"
        }.ToImmutableDictionary(), SectionKind.Round, false, false, false, []);
}

public sealed class ChainLink : Observable
{
    private readonly Func<LinkDraft> read;
    private readonly Action<LinkDraft> write;
    public string Id { get; }
    public int Index { get; }
    public Field Size { get; }
    public Field? Sweep { get; }
    public IReadOnlyList<Field> TurnEditors => Sweep is null ? [] : [Sweep];
    public bool IsArc => Sweep is not null;
    public string Caption => $"{Index}. {(IsArc ? "Дуга" : "Прямая")} · {Id}";
    public IReadOnlyList<Choice> Bases { get; } =
        [new("Axis", "Радиус по оси"), new("Inner", "Внутренний радиус"), new("Outer", "Наружный радиус")];
    public string Basis
    {
        get => read().Basis.ToString();
        set
        {
            if (Enum.TryParse<RadiusBasis>(value, out var basis) && basis != read().Basis)
            {
                write(read() with { Basis = basis, Size = "" });
                Changed();
                Size.Refresh();
            }
        }
    }

    public string Label
    {
        get => read().Label;
        set { if (value is not null && value != Label) { write(read() with { Label = value }); Changed(); } }
    }

    public bool Included
    {
        get => read().Included;
        set { if (value != Included) { write(read() with { Included = value }); Changed(); } }
    }

    internal ChainLink(int index, Func<LinkDraft> get, Action<LinkDraft> set)
    {
        Index = index + 1;
        read = get;
        write = set;
        Id = read().Id;
        var arc = read().Sweep != null;
        Size = new(Id, arc ? "Радиус" : "Длина", "мм", () => read().Size, v => write(read() with { Size = v }));
        if (arc) Sweep = new(Id + ".sweep", "Поворот со знаком", "°", () => read().Sweep!,
            v => write(read() with { Sweep = v }));
    }
}

internal static class Labels
{
    public static string Name(string key) => key switch
    {
        "A" => "A · Начальная полка", "C" => "C · Конечная полка",
        "B" => "B · Прямой участок", "L" => "L · Длина между торцами",
        "H" => "H · Обе ножки", "H1" => "H1 · Первая ножка", "H2" => "H2 · Вторая ножка",
        "W" => "W · Наружная ширина", "Hout" => "Hout · Высота до торцов",
        "Hout1" => "Hout1 · Первый торец", "Hout2" => "Hout2 · Второй торец",
        "Wax" => "Wax · Межосевая ширина", "Hax" => "Hax · Высота по оси",
        "Win" => "Win · Ширина просвета", "Hin" => "Hin · Высота просвета",
        "E1" => "E1 · Левый вылет", "E2" => "E2 · Правый вылет",
        "D1" => "D1 · Левая высота", "D2" => "D2 · Правая высота",
        "Wlegs" => "Wlegs · Наружная ширина ножек",
        "V1" => "V1 · До первой вершины", "V2" => "V2 · Вторая прямая", "V3" => "V3 · До торца",
        "phi" => "φ · Угол охвата", "alpha" => "α · Поворот", "beta" => "β · Между полками",
        "alpha1" => "α1 · Первый поворот", "alpha2" => "α2 · Второй поворот",
        _ when key.StartsWith("Rin", StringComparison.Ordinal) => key + " · Внутренний радиус",
        _ when key.StartsWith("Rout", StringComparison.Ordinal) => key + " · Наружный радиус",
        _ when key.StartsWith('R') => key + " · Осевой радиус",
        _ => key
    };
}
