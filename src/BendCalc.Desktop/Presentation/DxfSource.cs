using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using BendCalc.Dxf;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Export;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public enum DxfVerification { Unchecked, Matched, Changed, Missing, Unreadable }

/// <summary>A project keeps provenance but never an automatically dereferenced external path.</summary>
internal sealed record DxfOrigin(string Name, string Sha256, DxfUnit Unit, bool UserScale, DxfPathKind Kind,
    bool Reversed, double PlaneZmm, ImmutableArray<string> Used, ImmutableArray<string> Omitted, bool Edited = false)
{
    internal bool Partial => Omitted.Length != 0;

    internal static bool SafeName(string? name) => name is { Length: >= 1 and <= 255 } && name is not ("." or "..") &&
        !name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c));

    internal void Validate()
    {
        static bool Id(string? id) => id is { Length: >= 3 and <= 18 } && id[1] == ':' &&
            (id[0] == 'E' && id[2..].All(char.IsAsciiDigit) || id[0] == 'H' && id[2..].All(char.IsAsciiHexDigit));
        if (!SafeName(Name) || Sha256.Length != 64 || !Sha256.All(char.IsAsciiHexDigit) ||
            !Enum.IsDefined(Unit) || !Enum.IsDefined(Kind) || !double.IsFinite(PlaneZmm) ||
            Used.IsDefaultOrEmpty || Omitted.IsDefault || Used.Length > GeometryBuilder.MaxElements ||
            (Used.Length + Omitted.Length) > 20_000 || Used.Concat(Omitted).Any(x => !Id(x)) ||
            Used.Concat(Omitted).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Used.Length + Omitted.Length)
            throw new FormatException("Повреждены сведения об источнике DXF.");
    }

    internal string Description => $"{Name} · {DxfWorkspace.UnitLabel(Unit)}{(UserScale ? " (вручную)" : "")} · " +
        $"XY, Z = {Raw(PlaneZmm)} мм · {DxfWorkspace.KindLabel(Kind)} · {(Reversed ? "обратный" : "исходный")} обход" +
        (Edited ? " · копия изменена" : "");
    internal IEnumerable<ReportItem> Report()
    {
        yield return new("Источник DXF", Description);
        yield return new("SHA-256 при импорте", Sha256);
        foreach (var ids in Used.Chunk(32)) yield return new("Включено из DXF", string.Join(", ", ids));
        foreach (var ids in Omitted.Chunk(32)) yield return new("Исключено из DXF", string.Join(", ", ids));
    }
}

internal static class DxfFiles
{
    internal static byte[] Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long length = file.Length;
        if (length is < 1 or > DxfExchange.MaxBytes)
            throw new InvalidDataException("Ожидается непустой DXF размером до 8 МиБ.");
        byte[] data = new byte[(int)length];
        file.ReadExactly(data);
        if (file.ReadByte() != -1) throw new IOException("Файл изменился во время чтения.");
        return data;
    }

    internal static DxfVerification Compare(string path, string expected)
    {
        try
        {
            string digest = Convert.ToHexStringLower(SHA256.HashData(Read(path)));
            return string.Equals(digest, expected, StringComparison.OrdinalIgnoreCase)
                ? DxfVerification.Matched : DxfVerification.Changed;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        { return DxfVerification.Missing; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
            or NotSupportedException) { return DxfVerification.Unreadable; }
    }

    internal static void WriteNew(string path, byte[] data)
    {
        string target = Path.GetFullPath(path);
        if (!Path.GetExtension(target).Equals(".dxf", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Выберите имя с расширением .dxf.");
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(data);
                stream.Flush(true);
            }
            File.Move(temp, target, overwrite: false);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }
}
