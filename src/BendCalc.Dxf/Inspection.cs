using System.Globalization;
using System.Security.Cryptography;

namespace BendCalc.Dxf;

public static partial class DxfExchange
{
    public const int MaxBytes = 8 * 1024 * 1024;
    internal const int MaxPairs = 250_000;
    internal const int MaxEntities = 20_000;

    /// <summary>Read-only inventory. Invalid structural boundaries make the entire file unusable.</summary>
    public static DxfDocument Inspect(byte[] source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var snapshot = source.Length <= MaxBytes ? source.ToArray() : source;
        string digest = Convert.ToHexStringLower(SHA256.HashData(snapshot));
        var reader = new Inventory();
        try
        {
            if (snapshot.Length > MaxBytes) throw new DxfProblem("Превышен лимит DXF: 8 МиБ.");
            reader.Parse(Group.Read(snapshot));
            return new(digest, reader.Units, reader.Entries, reader.Diagnostics, true);
        }
        catch (DxfProblem problem)
        {
            reader.Diagnostics.Add(problem.Diagnostic);
            return new(digest, reader.Units, reader.Entries, reader.Diagnostics, false);
        }
    }
}

internal sealed class Inventory
{
    internal int? Units { get; private set; }
    internal List<Entry> Entries { get; } = [];
    internal List<DxfDiagnostic> Diagnostics { get; } = [];
    private readonly HashSet<ulong> handles = [];
    private readonly Dictionary<ulong, string> blockRecords = [];

    internal void Parse(List<Group> groups)
    {
        var sections = new HashSet<string>(StringComparer.Ordinal);
        (int First, int End)? entities = null;
        (int First, int End)? blocks = null;
        int i = 0;
        while (i < groups.Count - 1)
        {
            var open = groups[i++];
            if (!Is(open, "SECTION") || i >= groups.Count || groups[i].Code != 2)
                throw new DxfProblem("Ожидалось начало секции и её имя.", open.Line);
            string name = groups[i++].Value.ToUpperInvariant();
            if (!sections.Add(name)) throw new DxfProblem($"Повторена секция {name}.", open.Line);
            int start = i;
            while (i < groups.Count && !Is(groups[i], "ENDSEC"))
            {
                if (Is(groups[i], "SECTION") || Is(groups[i], "EOF"))
                    throw new DxfProblem($"Нарушена граница секции {name}.", groups[i].Line);
                ++i;
            }
            if (i >= groups.Count) throw new DxfProblem("Не найден ENDSEC.", open.Line);
            switch (name)
            {
                case "HEADER": Header(groups, start, i); break;
                case "TABLES": Tables(Record.Read(groups, start, i)); break;
                case "BLOCKS": blocks = (start, i); break;
                case "ENTITIES": entities = (start, i); break;
                case "CLASSES" or "OBJECTS" or "THUMBNAILIMAGE" or "ACDSDATA":
                    break; // Non-entity sections are not geometry or executable input.
                default: throw new DxfProblem("Неизвестная секция DXF.", open.Line);
            }
            ++i;
        }
        if (!entities.HasValue) throw new DxfProblem("Нет секции ENTITIES.");
        // Space ownership is defined by BLOCK_RECORD names, not by hard-coded handles
        // or the order in which sections happen to occur in the file.
        if (blocks is { } b) Blocks(Record.Read(groups, b.First, b.End));
        Objects(Record.Read(groups, entities.Value.First, entities.Value.End));
        if (Units is null or < 1 or > 24)
            Diagnostics.Add(new("BC-014", "$INSUNITS", "Масштаб не указан или не определён.",
                "Перед импортом явно укажите единицу исходного чертежа.", false));
        else if (!Enum.IsDefined(typeof(DxfUnit), Units.Value))
            Diagnostics.Add(new("BC-014", "$INSUNITS", "Единицы файла не поддерживаются.",
                "Пересохраните чертёж в поддерживаемых единицах, не подменяя масштаб.", false));
    }

    private static bool Is(Group g, string type) =>
        g.Code == 0 && g.Value.Equals(type, StringComparison.OrdinalIgnoreCase);

    private void Header(List<Group> groups, int from, int to)
    {
        for (int i = from; i < to; ++i)
        {
            var g = groups[i];
            if (g.Code == 0) throw new DxfProblem("Объект внутри HEADER.", g.Line);
            if (g.Code != 9 || !g.Value.Equals("$INSUNITS", StringComparison.OrdinalIgnoreCase)) continue;
            if (Units.HasValue || i + 1 >= to || groups[i + 1].Code != 70 ||
                (i + 2 < to && groups[i + 2].Code != 9))
                throw new DxfProblem("Неверная или повторная запись $INSUNITS.", g.Line, "$INSUNITS", "BC-014");
            Units = groups[i + 1].Integer();
        }
    }

    private void Tables(List<Record> records)
    {
        var tables = new HashSet<string>(StringComparer.Ordinal);
        var blockNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        ulong? tableHandle = null;
        foreach (var record in records)
        {
            // Group 5 in DIMSTYLE is not a handle; its own identifier uses 105.
            var handle = Register(record, record.Kind == "DIMSTYLE" ? 105 : 5);
            if (record.Kind == "TABLE")
            {
                string? name = record.One(2)?.Value.ToUpperInvariant();
                if (current is not null || string.IsNullOrEmpty(name) || !tables.Add(name))
                    throw new DxfProblem("Вложенная, повторная или безымянная таблица.", record.Line);
                current = name;
                tableHandle = handle;
            }
            else if (current is null)
                throw new DxfProblem("Запись вне TABLE/ENDTAB.", record.Line);
            else if (record.Kind == "ENDTAB") current = null;
            else if (record.Kind != current)
                throw new DxfProblem("Тип записи не совпадает с именем таблицы.", record.Line);
            else if (current == "BLOCK_RECORD")
            {
                string? name = record.One(2)?.Value;
                if (handle is null || string.IsNullOrEmpty(name) || !blockNames.Add(name))
                    throw new DxfProblem("Неоднозначная или неполная запись BLOCK_RECORD.", record.Line);
                if (record.One(330) is Group owner && Reference(owner) != tableHandle)
                    throw new DxfProblem("Владелец BLOCK_RECORD не совпадает с таблицей.", owner.Line);
                blockRecords.Add(handle.Value, name);
            }
        }
        if (current is not null) throw new DxfProblem("Таблица не закрыта ENDTAB.");
    }

    private void Blocks(List<Record> records)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        for (int i = 0; i < records.Count; ++i)
        {
            var record = records[i];
            Register(record);
            if (record.Kind == "BLOCK")
            {
                string? name = record.One(2)?.Value;
                if (current is not null || string.IsNullOrEmpty(name) || !names.Add(name))
                    throw new DxfProblem("Вложенный, повторный или безымянный BLOCK.", record.Line);
                if (record.Integer(70, -1) is < 0 or > 127)
                    throw new DxfProblem("Не заданы или недопустимы флаги BLOCK.", record.Line);
                record.Number(10);
                record.Number(20);
                record.Number(30, 0);
                current = name;
                CheckBlockOwner(record, current);
                if (!IsModelBlock(name) && !IsPaperBlock(name))
                    Diagnostics.Add(new("BC-015", "BLOCKS:" + name,
                        "Определение блока не разворачивается.",
                        "Вставки в ENTITIES перечислены отдельно. При необходимости разбейте блок в исходной САПР.",
                        false, record.Line));
            }
            else if (current is null)
                throw new DxfProblem("Запись вне границ BLOCK/ENDBLK.", record.Line);
            else if (record.Kind == "ENDBLK")
            {
                CheckBlockOwner(record, current);
                current = null;
            }
            else if (IsModelBlock(current))
                throw new DxfProblem("Неожиданная геометрия в определении *Model_Space.", record.Line);
            else if (record.Kind is "VERTEX" or "SEQEND" or "ATTRIB")
                throw new DxfProblem("Запись вне составного объекта в BLOCK.", record.Line);
            else Children(records, ref i, "BLOCKS:" + current);
        }
        if (current is not null) throw new DxfProblem("Блок не закрыт ENDBLK.");
    }

    private void CheckBlockOwner(Record record, string expected)
    {
        if (record.One(330) is Group owner && (!blockRecords.TryGetValue(Reference(owner), out string? name)
            || !expected.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new DxfProblem("Владелец BLOCK/ENDBLK не согласован с BLOCK_RECORD.", owner.Line);
    }

    // Legacy R12 layouts use the '$' prefix instead of '*'.
    private static bool IsModelBlock(string name) => name.Equals("*Model_Space", StringComparison.OrdinalIgnoreCase)
        || name.Equals("$Model_Space", StringComparison.OrdinalIgnoreCase);

    private static bool IsPaperBlock(string name) =>
        (name.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase) ||
         name.StartsWith("$Paper_Space", StringComparison.OrdinalIgnoreCase))
        && name.AsSpan("*Paper_Space".Length).IndexOfAnyExceptInRange('0', '9') < 0;

    private static ulong Reference(Group g)
    {
        if (g.Value.Length is 0 or > 16 || !ulong.TryParse(g.Value, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out ulong number) || number == 0)
            throw new DxfProblem("Неверный идентификатор объекта или его владельца.", g.Line);
        return number;
    }

    private ulong? Register(Record record, int code = 5)
    {
        if (record.One(code) is not Group group) return null;
        ulong number = Reference(group);
        if (!handles.Add(number)) throw new DxfProblem("Повторяющийся идентификатор объекта.", group.Line);
        return number;
    }

    private bool InModel(Record record, string id, bool? inherited = null, ulong? parent = null)
    {
        bool? model = inherited;
        if (record.One(330) is Group owner)
        {
            ulong number = Reference(owner);
            if (number != parent)
            {
                if (!blockRecords.TryGetValue(number, out string? name))
                    throw new DxfProblem("Владелец объекта не найден в BLOCK_RECORD.", owner.Line, id);
                if (IsModelBlock(name)) Check(true);
                else if (IsPaperBlock(name)) Check(false);
                else throw new DxfProblem("Объект принадлежит определению блока, а не модели или листу.", owner.Line, id);
            }
        }
        if (record.One(67) is Group flag)
        {
            int space = flag.Integer();
            if (space is not (0 or 1)) throw new DxfProblem("Недопустимый код пространства 67.", flag.Line, id);
            Check(space == 0);
        }
        if (record.One(410) is Group layout)
        {
            if (layout.Value.Length == 0) throw new DxfProblem("Пустое имя пространства 410.", layout.Line, id);
            Check(layout.Value.Equals("Model", StringComparison.OrdinalIgnoreCase));
        }
        return model ?? true; // Legacy entities without space metadata are model-space entities.

        void Check(bool value)
        {
            if (model.HasValue && model.Value != value)
                throw new DxfProblem("Противоречат друг другу владелец и пространство (330/67/410).", record.Line, id);
            model = value;
        }
    }

    private List<Record> Children(List<Record> records, ref int i, string id)
    {
        var record = records[i];
        if (record.Kind != "POLYLINE" && !(record.Kind == "INSERT" && record.Integer(66, 0) == 1))
            return [];
        string childType = record.Kind == "POLYLINE" ? "VERTEX" : "ATTRIB";
        List<Record> children = [];
        while (i + 1 < records.Count && records[i + 1].Kind == childType)
        {
            Register(records[++i]);
            children.Add(records[i]);
        }
        if (i + 1 >= records.Count || records[i + 1].Kind != "SEQEND")
            throw new DxfProblem("Не завершена последовательность SEQEND.", record.Line, id);
        Register(records[++i]);
        return children;
    }

    private void Objects(List<Record> records)
    {
        for (int i = 0; i < records.Count; ++i)
        {
            var record = records[i];
            if (Entries.Count >= DxfExchange.MaxEntities)
                throw new DxfProblem("Слишком много объектов ENTITIES.", record.Line);
            if (record.Kind is "VERTEX" or "SEQEND" or "ATTRIB" or "BLOCK" or "ENDBLK")
                throw new DxfProblem("Обнаружена запись вне своего составного объекта.", record.Line);

            ulong? number = Register(record);
            string? handle = record.One(5)?.Value.ToUpperInvariant();
            string id = handle is null ? "E:" + (Entries.Count + 1).ToString(CultureInfo.InvariantCulture) : "H:" + handle;
            string layer = record.One(8)?.Value ?? throw new DxfProblem("Нет имени слоя (группа 8).", record.Line, id);
            if (layer.Length is 0 or > 255) throw new DxfProblem("Неверное имя слоя.", record.Line, id);
            bool model = InModel(record, id);
            var vertices = Children(records, ref i, id);

            try
            {
                foreach (var vertex in vertices) InModel(vertex, id, model, number);
                if (records[i].Kind == "SEQEND") InModel(records[i], id, model, number);
                var shape = EntityReader.Read(record, id, vertices);
                var info = new DxfEntity(id, handle, record.Kind, layer, model, true, null,
                    record.Line, shape.Edges.Count, shape.Plane, shape.Reflected)
                {
                    DeclaredClosed = record.Kind == "CIRCLE" || record.Kind is "LWPOLYLINE" or "POLYLINE"
                        && (record.Integer(70, 0) & 1) != 0
                };
                Entries.Add(new(info, shape.Edges));
            }
            catch (DxfProblem problem)
            {
                var info = new DxfEntity(id, handle, record.Kind, layer, model, false,
                    problem.Message, record.Line, 0, null, false);
                Entries.Add(new(info, []));
                Diagnostics.Add(problem.Diagnostic with
                {
                    Target = id, IsError = false, Line = problem.Diagnostic.Line ?? record.Line
                });
            }
        }
    }
}
