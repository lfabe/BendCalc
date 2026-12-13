using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace BendCalc.Infrastructure.Export;

public enum XlsxCellKind { Blank, Text, Number, Boolean, FormulaOmitted, Error }
public sealed record XlsxCell(int Column, XlsxCellKind Kind, string? Value);
public sealed record XlsxRow(int RowNumber, IReadOnlyList<XlsxCell> Cells);
public sealed record XlsxTable(string SheetName, IReadOnlyList<XlsxRow> Rows);

/// <summary>Bounded SpreadsheetML interchange. External links and cells' executable contents are not opened.</summary>
public static class XlsxExchange
{
    private const int MaxColumns = 512;
    private const int MaxRows = 100_000;
    private const int MaxCells = 1_000_000;
    private const int MaxCellChars = 32_767;
    private const long MaxPart = 64L * 1024 * 1024;
    private const long MaxArchive = 96L * 1024 * 1024;
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = OfficeRel;
    private static readonly XNamespace Pack = PackageRel;
    private static readonly XNamespace Types = ContentTypes;

    public static IReadOnlyList<string> ReadSheetNames(string path)
    {
        using var stream = OpenPackage(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        return ReadMetadata(Inventory(zip)).Sheets.Select(x => x.Name).ToArray();
    }

    public static XlsxTable Read(string path, string explicitSheetName, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(explicitSheetName);
        token.ThrowIfCancellationRequested();
        using var stream = OpenPackage(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = Inventory(zip);
        var meta = ReadMetadata(entries);
        var definition = meta.Sheets.SingleOrDefault(s => StringComparer.Ordinal.Equals(s.Name, explicitSheetName))
            ?? throw new ArgumentException("Лист не найден; выберите имя из книги.", nameof(explicitSheetName));
        if (!meta.Targets.TryGetValue(definition.Relation, out var target) || !target.Type.EndsWith("/worksheet", StringComparison.Ordinal))
            throw new FormatException("Выбранный лист не является поддерживаемой вкладкой с таблицей.");
        var root = Part(entries, target.Part);
        if (root.Name != Ns + "worksheet") throw new FormatException("Неверный формат листа.");
        var stringTargets = meta.Targets.Values.Where(x => x.Type == OfficeRel + "/sharedStrings").Take(2).ToArray();
        if (stringTargets.Length > 1) throw new FormatException("Неоднозначный раздел общих строк.");
        var stringsTarget = stringTargets.SingleOrDefault();
        var strings = stringsTarget is null ? [] : ReadStrings(Part(entries, stringsTarget.Part));
        var sheetData = One(root, Ns + "sheetData") ?? throw new FormatException("В листе нет данных таблицы.");
        var formats = ReadFormats(meta, entries);
        var list = new List<XlsxRow>();
        var lastRow = 0;
        var total = 0;
        foreach (var row in sheetData.Elements(Ns + "row"))
        {
            token.ThrowIfCancellationRequested();
            var index = (string?)row.Attribute("r") is { } raw ? Positive(raw) : lastRow + 1;
            if (index <= lastRow || index > MaxRows) throw new FormatException("У листа недопустимый номер или порядок строк.");
            lastRow = index;
            var cells = new List<XlsxCell>();
            var last = 0;
            foreach (var cell in row.Elements(Ns + "c"))
            {
                if (++total > MaxCells) throw new FormatException("Слишком много ячеек.");
                var col = (string?)cell.Attribute("r") is { } reference ? Column(reference, index) : last + 1;
                if (col <= last || col > MaxColumns) throw new FormatException("Недопустимый номер или порядок столбцов.");
                last = col;
                cells.Add(ReadCell(cell, col, strings, formats));
            }
            list.Add(new XlsxRow(index, cells.AsReadOnly()));
        }
        return new XlsxTable(definition.Name, list.AsReadOnly());
    }

    public static void WriteNew(string path, string sheetName, IReadOnlyList<string> headers,
                                IEnumerable<IReadOnlyList<CsvValue>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        if (sheetName.Length > 31 || sheetName.Any(c => char.IsControl(c) || "[]:*?/\\".Contains(c)) ||
            sheetName.StartsWith('\'') || sheetName.EndsWith('\''))
            throw new ArgumentException("Недопустимое имя листа.", nameof(sheetName));
        if (headers.Count is < 1 or > MaxColumns) throw new ArgumentException("Недопустимое число столбцов.", nameof(headers));
        var full = RequireXlsx(path);
        var temp = Path.Combine(Path.GetDirectoryName(full)!, "." + Guid.NewGuid().ToString("N") + ".xlsx.tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    WriteXml(zip, "[Content_Types].xml", new XElement(Types + "Types",
                        new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                        new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                        new XElement(Types + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                        new XElement(Types + "Override", new XAttribute("PartName", "/xl/worksheets/sheet1.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))));
                    WriteXml(zip, "_rels/.rels", RelationshipPart("officeDocument", "xl/workbook.xml"));
                    WriteXml(zip, "xl/_rels/workbook.xml.rels", RelationshipPart("worksheet", "worksheets/sheet1.xml"));
                    WriteXml(zip, "xl/workbook.xml", new XElement(Ns + "workbook",
                        new XAttribute(XNamespace.Xmlns + "r", Rel),
                        new XElement(Ns + "sheets", new XElement(Ns + "sheet", new XAttribute("name", sheetName),
                            new XAttribute("sheetId", 1), new XAttribute(Rel + "id", "rId1")))));
                    using var output = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
                    using var writer = XmlWriter.Create(output, WriterSettings);
                    writer.WriteStartDocument();
                    writer.WriteStartElement("worksheet", Ns.NamespaceName);
                    writer.WriteStartElement("sheetData", Ns.NamespaceName);
                    WriteRow(writer, 1, headers.Select(CsvValue.Text));
                    var row = 1;
                    long characterBudget = headers.Sum(x => (long)x.Length);
                    foreach (var values in rows)
                    {
                        if (++row > MaxRows || (long)row * headers.Count > MaxCells || values is null || values.Count != headers.Count)
                            throw new ArgumentException("Несогласованный размер таблицы.", nameof(rows));
                        characterBudget += values.Sum(x => (long)x.Raw.Length);
                        if (characterBudget > MaxPart / 8) throw new ArgumentException("Слишком большой текст таблицы.", nameof(rows));
                        WriteRow(writer, row, values);
                    }
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    writer.WriteEndDocument();
                }
                file.Flush(flushToDisk: true);
            }
            if (new FileInfo(temp).Length > MaxArchive) throw new IOException("Слишком большая выходная книга.");
            using (var validation = ZipFile.OpenRead(temp)) _ = Inventory(validation);
            File.Move(temp, full, overwrite: false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void WriteRow(XmlWriter writer, int row, IEnumerable<CsvValue> values)
    {
        writer.WriteStartElement("row", Ns.NamespaceName);
        writer.WriteAttributeString("r", row.ToString(CultureInfo.InvariantCulture));
        var col = 0;
        foreach (var value in values)
        {
            var text = value.Raw;
            if (text.Length > MaxCellChars) throw new ArgumentException("Текст ячейки слишком длинный.");
            writer.WriteStartElement("c", Ns.NamespaceName);
            writer.WriteAttributeString("r", ColumnName(++col) + row.ToString(CultureInfo.InvariantCulture));
            if (value.IsNumber) writer.WriteElementString("v", Ns.NamespaceName, text);
            else
            {
                writer.WriteAttributeString("t", "inlineStr");
                writer.WriteStartElement("is", Ns.NamespaceName);
                writer.WriteStartElement("t", Ns.NamespaceName);
                writer.WriteAttributeString("xml", "space", XNamespace.Xml.NamespaceName, "preserve");
                writer.WriteString(text);
                writer.WriteEndElement();
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static XlsxCell ReadCell(XElement cell, int col, IReadOnlyList<string> strings, IReadOnlyList<int> formats)
    {
        var formula = One(cell, Ns + "f");
        var numericValue = One(cell, Ns + "v");
        var inlineValue = One(cell, Ns + "is");
        if (numericValue is not null && inlineValue is not null)
            throw new FormatException("В ячейке смешаны два формата значения.");
        if (formula is not null)
        {
            if ((string?)formula.Attribute("t") is {} formulaType && formulaType is not ("normal" or "shared")
                || formula.Attribute("ref") is not null)
                throw new FormatException("В выбранном листе есть формула с диапазоном результатов; вставьте значения в отдельный лист.");
            return new(col, XlsxCellKind.FormulaOmitted, null);
        }
        if (numericValue?.HasElements == true)
            throw new FormatException("Числовое или строковое значение не может содержать вложенную разметку.");
        var value = (string?)numericValue;
        var type = (string?)cell.Attribute("t") ?? "n";
        if (type == "inlineStr")
            return new(col, XlsxCellKind.Text, CheckedText(PlainText(inlineValue)));
        if (value is null || (type == "n" && value.Length == 0))
            return new(col, XlsxCellKind.Blank, null);
        if (type == "n")
        {
            var style = 0;
            if ((string?)cell.Attribute("s") is { } styleText &&
                !int.TryParse(styleText, NumberStyles.None, CultureInfo.InvariantCulture, out style))
                throw new FormatException("Некорректная ссылка на стиль ячейки.");
            if (style < 0 || style >= formats.Count) throw new FormatException("Не найден стиль ячейки.");
            if (!IsUnambiguousNumericFormat(formats[style]))
                return new(col, XlsxCellKind.Error, "Числовая ячейка имеет формат даты, процента или иной неоднозначный формат.");
        }
        return type switch
        {
            "s" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index >= 0 && index < strings.Count
                => new(col, XlsxCellKind.Text, strings[index]),
            "s" => throw new FormatException("Повреждённая ссылка на общую строку."),
            "str" => new(col, XlsxCellKind.Text, CheckedText(value)),
            "n" when double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) &&
                !double.IsSubnormal(n) && (n != 0 || IsExplicitNumericZero(value))
                => new(col, XlsxCellKind.Number, CheckedText(value)),
            "b" when value is "0" or "1" => new(col, XlsxCellKind.Boolean, value),
            "e" => new(col, XlsxCellKind.Error, CheckedText(value)),
            _ => new(col, XlsxCellKind.Error, "Неподдерживаемое значение ячейки.")
        };
    }

    private static IReadOnlyList<int> ReadFormats(Workbook meta, IReadOnlyDictionary<string, ZipArchiveEntry> entries)
    {
        var styles = meta.Targets.Values.Where(x => x.Type == OfficeRel + "/styles").Take(2).ToArray();
        if (styles.Length == 0) return [0];
        if (styles.Length != 1) throw new FormatException("Неоднозначный раздел стилей.");
        var root = Part(entries, styles[0].Part);
        if (root.Name != Ns + "styleSheet") throw new FormatException("Неверный формат стилей.");
        var xfs = One(root, Ns + "cellXfs");
        if (xfs is null) return [0];
        var result = new List<int>();
        foreach (var style in xfs.Elements(Ns + "xf"))
        {
            if (result.Count >= 65_536 || !int.TryParse((string?)style.Attribute("numFmtId") ?? "0",
                NumberStyles.None, CultureInfo.InvariantCulture, out var format))
                throw new FormatException("Неверный числовой формат стиля.");
            result.Add(format);
        }
        return result.Count > 0 ? result : [0];
    }

    private static bool IsUnambiguousNumericFormat(int id) => id is 0 or 1 or 2 or 3 or 4 or 11 or 12 or 13 or 37 or 38 or 39 or 40 or 48;

    private static XElement? One(XElement parent, XName name)
    {
        using var children = parent.Elements(name).GetEnumerator();
        if (!children.MoveNext()) return null;
        var child = children.Current;
        if (children.MoveNext()) throw new FormatException("Повторный обязательный элемент XLSX.");
        return child;
    }

    private static bool IsExplicitNumericZero(string value)
    {
        var i = value.IndexOfAny(['e', 'E']);
        var significand = i < 0 ? value : value[..i];
        return !significand.Any(d => d is >= '1' and <= '9');
    }

    private static string CheckedText(string text) => text.Length <= MaxCellChars ? text :
        throw new FormatException("Недопустимая длина текста ячейки.");
    private static string PlainText(XElement? value)
    {
        if (value is null) return "";
        var simple = One(value, Ns + "t");
        var runs = value.Elements(Ns + "r").ToArray();
        if (simple is not null && (simple.HasElements || runs.Length > 0))
            throw new FormatException("Неоднозначная строка XLSX.");
        if (simple is not null) return simple.Value;
        var result = new StringBuilder();
        foreach (var run in runs)
        {
            var text = One(run, Ns + "t");
            if (text is null || text.HasElements) throw new FormatException("Недопустимый элемент форматированной строки.");
            result.Append(text.Value);
            if (result.Length > MaxCellChars) throw new FormatException("Недопустимая длина текста ячейки.");
        }
        return result.ToString();
    }
    private static IReadOnlyList<string> ReadStrings(XElement root)
    {
        if (root.Name != Ns + "sst") throw new FormatException("Неверный раздел общих строк.");
        var strings = root.Elements(Ns + "si").Take(MaxCells + 1).Select(x => CheckedText(PlainText(x))).ToArray();
        if (strings.Length > MaxCells) throw new FormatException("Слишком много общих строк.");
        return strings;
    }

    private sealed record Sheet(string Name, string Relation);
    private sealed record Target(string Type, string Part);
    private sealed record Workbook(IReadOnlyList<Sheet> Sheets, IReadOnlyDictionary<string, Target> Targets);

    private static Workbook ReadMetadata(IReadOnlyDictionary<string, ZipArchiveEntry> parts)
    {
        var types = Part(parts, "[Content_Types].xml");
        if (types.Name != Types + "Types" || types.Elements().Any(x =>
            ((string?)x.Attribute("ContentType"))?.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) == true))
            throw new FormatException("Форматы с макросами не поддерживаются.");
        var packageRels = Part(parts, "_rels/.rels");
        var roots = packageRels.Elements(Pack + "Relationship")
            .Where(r => (string?)r.Attribute("Type") == OfficeRel + "/officeDocument").Take(2).ToArray();
        if (packageRels.Name != Pack + "Relationships" || roots.Length != 1 ||
            ((string?)roots[0].Attribute("TargetMode") is { } modeRoot && modeRoot != "Internal") ||
            ((string?)roots[0].Attribute("Target") is not ("xl/workbook.xml" or "/xl/workbook.xml")))
            throw new FormatException("Неверная или неоднозначная ссылка на книгу.");
        var wb = Part(parts, "xl/workbook.xml");
        var relationships = Part(parts, "xl/_rels/workbook.xml.rels");
        if (wb.Name != Ns + "workbook" || relationships.Name != Pack + "Relationships")
            throw new FormatException("Неверный формат книги.");
        var targets = new Dictionary<string, Target>(StringComparer.Ordinal);
        foreach (var relationship in relationships.Elements(Pack + "Relationship"))
        {
            if ((string?)relationship.Attribute("TargetMode") is { } mode && mode != "Internal") continue;
            var type = (string?)relationship.Attribute("Type") ?? "";
            if (type != OfficeRel + "/worksheet" && type != OfficeRel + "/sharedStrings" && type != OfficeRel + "/styles") continue;
            var key = (string?)relationship.Attribute("Id");
            var path = (string?)relationship.Attribute("Target");
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(path) || path.Contains(':') || path.Contains('\\') ||
                path.Contains('%') || path.Contains('#') || path.Contains('?') || path.Split('/').Any(p => p is ".." or "."))
                throw new FormatException("Неверная внутренняя ссылка XLSX.");
            var part = path.StartsWith('/') ? path[1..] : "xl/" + path;
            if (!part.StartsWith("xl/", StringComparison.Ordinal) || !part.EndsWith(".xml", StringComparison.Ordinal) ||
                !targets.TryAdd(key, new(type, part)))
                throw new FormatException("Недопустимая или повторная внутренняя ссылка XLSX.");
        }
        var sheetParent = One(wb, Ns + "sheets") ?? throw new FormatException("В книге не найдены листы.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sheets = new List<Sheet>();
        var sheetIds = new HashSet<int>();
        var sheetRelations = new HashSet<string>(StringComparer.Ordinal);
        var sheetParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in sheetParent.Elements(Ns + "sheet"))
        {
            var name = (string?)element.Attribute("name");
            var id = (string?)element.Attribute(Rel + "id");
            if (string.IsNullOrWhiteSpace(name) || name.Length > 31 || string.IsNullOrEmpty(id) || !names.Add(name) ||
                !sheetRelations.Add(id) || !sheetIds.Add(Positive((string?)element.Attribute("sheetId") ?? "")))
                throw new FormatException("Пустое или повторное имя или описание листа.");
            if (targets.TryGetValue(id, out var target) && target.Type == OfficeRel + "/worksheet")
            {
                if (!sheetParts.Add(target.Part)) throw new FormatException("Несколько листов используют одну часть таблицы.");
                sheets.Add(new Sheet(name, id));
            }
        }
        if (sheets.Count == 0) throw new FormatException("Нет поддерживаемых табличных листов.");
        return new Workbook(sheets, targets);
    }

    private static FileStream OpenPackage(string path)
    {
        var stream = File.OpenRead(RequireXlsx(path));
        if (stream.Length > MaxArchive) { stream.Dispose(); throw new FormatException("Слишком большая книга."); }
        return stream;
    }
    private static string RequireXlsx(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Ожидалось расширение .xlsx.", nameof(path));
        return full;
    }
    private static IReadOnlyDictionary<string, ZipArchiveEntry> Inventory(ZipArchive zip)
    {
        if (zip.Entries.Count > 2_048) throw new FormatException("Слишком много частей книги.");
        var lookup = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            if (entry.Length > MaxPart || (total += entry.Length) > MaxArchive * 2 ||
                !lookup.TryAdd(entry.FullName, entry) || entry.FullName.Contains('\\') ||
                entry.FullName.Split('/').Any(p => p is "." or ".."))
                throw new FormatException("Недопустимый состав архива XLSX.");
        }
        return lookup;
    }
    private static XElement Part(IReadOnlyDictionary<string, ZipArchiveEntry> parts, string part)
    {
        if (!parts.TryGetValue(part, out var entry)) throw new FormatException("Отсутствует обязательная часть XLSX.");
        using var input = entry.Open();
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxPart
        });
        return XElement.Load(reader, LoadOptions.PreserveWhitespace);
    }
    private static XmlWriterSettings WriterSettings => new() { Encoding = new UTF8Encoding(false, true), CheckCharacters = true };
    private static void WriteXml(ZipArchive zip, string path, XElement content)
    {
        using var stream = zip.CreateEntry(path).Open();
        using var writer = XmlWriter.Create(stream, WriterSettings);
        content.Save(writer);
    }
    private static XElement RelationshipPart(string type, string path) => new(Pack + "Relationships",
        new XElement(Pack + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", OfficeRel + "/" + type), new XAttribute("Target", path)));
    private static int Positive(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
        ? n : throw new FormatException("Неверный номер строки.");
    private static int Column(string reference, int expectedRow)
    {
        var pos = 0;
        var n = 0;
        while (pos < reference.Length && reference[pos] is >= 'A' and <= 'Z')
        {
            n = n * 26 + reference[pos++] - 'A' + 1;
            if (n > MaxColumns) throw new FormatException("Превышено число столбцов XLSX.");
        }
        if (n < 1 || pos == reference.Length || Positive(reference[pos..]) != expectedRow)
            throw new FormatException("Некорректный адрес ячейки.");
        return n;
    }
    private static string ColumnName(int value)
    {
        Span<char> buffer = stackalloc char[3];
        var i = buffer.Length;
        while (value > 0) { value--; buffer[--i] = (char)('A' + value % 26); value /= 26; }
        return new string(buffer[i..]);
    }
}
