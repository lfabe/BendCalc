using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BendCalc.Infrastructure.Projects;

public sealed record ProjectSnapshot(Guid ProjectId, long Revision, int SourceSchemaVersion, string Fingerprint, JsonElement Data, string? ParentFingerprint = null, bool? BackupIdentityVerified = null);
public sealed class ProjectConflictException(string message) : IOException(message);
public sealed class UnsupportedProjectVersionException(string message) : IOException(message);

/// <summary>Stores opaque application snapshots without executing or trusting their values.</summary>
public sealed class ProjectStore
{
    public const int CurrentSchemaVersion = 2;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    public const int MaxFileBytes = 8 * 1024 * 1024;
    private const int MaxDepth = 32;
    private const int MaxNodes = 100_000;

    public ProjectSnapshot Open(string path)
    {
        var full = LocalPath(path);
        RejectLink(full);
        return Decode(ReadBounded(full));
    }
    public ProjectSnapshot ReadBackup(string path)
    {
        var full = LocalPath(path);
        RejectLink(full);
        RejectLink(full + ".bak");
        var backup = Decode(ReadBounded(full + ".bak"));
        ProjectSnapshot? current = null;
        try { current = Decode(ReadBounded(full)); }
        catch (FileNotFoundException) { }
        catch (FormatException) { }
        if (current is null) return backup with { BackupIdentityVerified = false };
        if (!IsParent(backup, current)) throw new ProjectConflictException("Резервная копия не соответствует истории действующей ревизии проекта.");
        return backup with { BackupIdentityVerified = true };
    }

    public IReadOnlyList<string> ListRecoveryCopies(string path)
    {
        var full = LocalPath(path);
        var prefix = RecoveryPrefix(full);
        const string extension = ".bcproj";
        return Directory.EnumerateFiles(Path.GetDirectoryName(full)!)
            .Where(p =>
            {
                var name = Path.GetFileName(p);
                return name.StartsWith(prefix, StringComparison.Ordinal) &&
                       name.EndsWith(extension, StringComparison.Ordinal) &&
                       name.Length == prefix.Length + 32 + extension.Length &&
                       Guid.TryParseExact(name.Substring(prefix.Length, 32), "N", out _) &&
                       new FileInfo(p).LinkTarget is null;
            })
            .Order(StringComparer.Ordinal).ToArray();
    }

    public ProjectSnapshot Create(string path, Guid projectId, JsonElement data)
        => Write(LocalPath(path), projectId, 1, data, null);

    public ProjectSnapshot Save(string path, ProjectSnapshot previous, JsonElement data)
    {
        ArgumentNullException.ThrowIfNull(previous);
        if (previous.SourceSchemaVersion != CurrentSchemaVersion)
            throw new UnsupportedProjectVersionException("Откройте старый формат и сохраните мигрированную копию.");
        return Write(LocalPath(path), previous.ProjectId, checked(previous.Revision + 1), data, previous);
    }

    public ProjectSnapshot SaveMigratedCopy(string newPath, ProjectSnapshot previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        if (previous.SourceSchemaVersion != 1)
            throw new UnsupportedProjectVersionException("Миграция поддерживается только из формата 1.");
        return Write(LocalPath(newPath), previous.ProjectId, checked(previous.Revision + 1), previous.Data, null);
    }

    private static ProjectSnapshot Write(string full, Guid id, long revision, JsonElement data, ProjectSnapshot? previous)
    {
        RejectLink(full);
        RejectLink(full + ".lock");
        using var gate = new FileStream(full + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        RejectLink(full);
        CheckBackup(full + ".bak", previous);
        if (previous is null && (File.Exists(full) || Directory.Exists(full)))
            throw new ProjectConflictException("Файл или каталог уже существует. Выберите другой путь.");
        if (previous is not null && !Matches(full, previous))
            throw new ProjectConflictException("Проект изменён после открытия. Сохраните копию.");

        var temp = Path.Combine(Path.GetDirectoryName(full)!, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            if (id == Guid.Empty || revision < 1 || data.ValueKind != JsonValueKind.Object)
                throw new FormatException("Неверные данные проекта.");
            var nodes = 0;
            Validate(data, 1, ref nodes);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("schemaVersion", CurrentSchemaVersion);
                    writer.WriteString("projectId", id);
                    writer.WriteNumber("revision", revision);
                    if (previous is not null) writer.WriteString("parentSha256", previous.Fingerprint);
                    writer.WritePropertyName("data");
                    data.WriteTo(writer);
                    writer.WriteEndObject();
                }
                stream.Flush(flushToDisk: true);
            }
            var saved = Decode(ReadBounded(temp));
            if (previous is null)
                File.Move(temp, full, overwrite: false);
            else
            {
                CheckBackup(full + ".bak", previous);
                ReplaceWithVerifiedDisplacement(temp, full, previous);

            }
            return saved;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static string RecoveryPrefix(string full) => "." + Path.GetFileName(full) + ".recovery.";

    private static void ReplaceWithVerifiedDisplacement(string temp, string full, ProjectSnapshot previous)
    {
        RejectLink(full);
        var displaced = Path.Combine(Path.GetDirectoryName(full)!, RecoveryPrefix(full) + Guid.NewGuid().ToString("N") + ".bcproj");
        using (var guard = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            if (!SameRevision(guard, previous))
                throw new ProjectConflictException("Проект изменён во время записи. Сохраните копию.");
            File.Replace(temp, full, displaced);
        }

        // Replace may succeed while external software atomically swaps the name. Never drop
        // the displaced bytes: they become the ordinary backup only if they were the exact revision we read.
        if (!Matches(displaced, previous))
            throw new ProjectConflictException($"Обнаружена внешняя правка. Обе версии сохранены; копия: {Path.GetFileName(displaced)}.");
        CheckBackup(full + ".bak", previous);
        File.Move(displaced, full + ".bak", overwrite: true);
    }

    private static bool SameRevision(FileStream stream, ProjectSnapshot previous)
    {
        var actual = Decode(ReadBounded(stream));
        return actual.ProjectId == previous.ProjectId && actual.Revision == previous.Revision &&
            actual.SourceSchemaVersion == previous.SourceSchemaVersion &&
            StringComparer.Ordinal.Equals(actual.Fingerprint, previous.Fingerprint);
    }

    private static void CheckBackup(string path, ProjectSnapshot? previous)
    {
        RejectLink(path);
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        if (previous is not null && File.Exists(path))
        {
            try
            {
                var backup = Decode(ReadBounded(path));
                if (IsParent(backup, previous)) return;
            }
            catch (FormatException) { }
            catch (UnsupportedProjectVersionException) { }
        }
        throw new ProjectConflictException("Рядом существует незнакомый резервный файл. Сохраните проект под другим именем.");
    }

    private static void RejectLink(string path)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is not null || ((info.Exists || Directory.Exists(path)) &&
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
            throw new ProjectConflictException("Путь проекта или его служебного файла является ссылкой.");
    }

    private static bool IsParent(ProjectSnapshot backup, ProjectSnapshot current) =>
        backup.ProjectId == current.ProjectId && backup.SourceSchemaVersion == current.SourceSchemaVersion &&
        backup.Revision == current.Revision - 1 && current.ParentFingerprint is not null &&
        StringComparer.OrdinalIgnoreCase.Equals(backup.Fingerprint, current.ParentFingerprint);

    private static bool Matches(string path, ProjectSnapshot previous)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return SameRevision(stream, previous);
        }
        catch (FormatException) { return false; }
        catch (UnsupportedProjectVersionException) { return false; }
        catch (FileNotFoundException) { return false; }
    }

    private static string LocalPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)
            || (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile))
            throw new ArgumentException("Для проекта нужен локальный файловый путь.", nameof(path));
        var full = Path.GetFullPath(path);
        if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetExtension(full), ".bcproj"))
            throw new ArgumentException("Ожидалось расширение .bcproj.", nameof(path));
        return full;
    }

    private static byte[] ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadBounded(stream);
    }

    private static byte[] ReadBounded(FileStream stream)
    {
        var length = stream.Length;
        if (length is <= 0 or > MaxFileBytes)
            throw new FormatException("Неверный размер файла проекта.");
        var bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new FormatException("Файл изменился во время чтения.");
        return bytes;
    }

    private static ProjectSnapshot Decode(byte[] bytes)
    {
        try
        {
            _ = StrictUtf8.GetCharCount(bytes);
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = document.RootElement;
            var nodes = 0;
            Validate(root, 0, ref nodes);
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var schema) ||
                schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version))
                throw new FormatException("Версия формата проекта не определена.");
            if (version != 1 && version != CurrentSchemaVersion)
                throw new UnsupportedProjectVersionException($"Неподдерживаемая версия проекта: {version}.");
            var payloadName = version == 1 ? "draft" : "data";
            foreach (var property in root.EnumerateObject())
                if (property.Name is not ("schemaVersion" or "projectId" or "revision") && property.Name != payloadName &&
                    (version != CurrentSchemaVersion || property.Name != "parentSha256"))
                    throw new FormatException("Неизвестное поле оболочки проекта; файл не будет перезаписан.");
            if (!root.TryGetProperty("projectId", out var projectId) || projectId.ValueKind != JsonValueKind.String ||
                !projectId.TryGetGuid(out var id) || id == Guid.Empty ||
                !root.TryGetProperty("revision", out var rev) || rev.ValueKind != JsonValueKind.Number ||
                !rev.TryGetInt64(out var revision) || revision < 1 ||
                !root.TryGetProperty(payloadName, out var data) ||
                data.ValueKind != JsonValueKind.Object)
                throw new FormatException("В проекте отсутствуют корректные идентификатор, ревизия или данные.");
            string? parent = null;
            if (root.TryGetProperty("parentSha256", out var parentHash))
            {
                parent = parentHash.ValueKind == JsonValueKind.String ? parentHash.GetString() : null;
                if (parent is not { Length: 64 } || !parent.All(Uri.IsHexDigit) || revision < 2)
                    throw new FormatException("Неверный отпечаток предшествующей ревизии.");
            }
            return new ProjectSnapshot(id, revision, version, Convert.ToHexString(SHA256.HashData(bytes)), data.Clone(), parent);
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            throw new FormatException("Файл проекта не является допустимым JSON в UTF-8.", ex);
        }
    }

    private static void Validate(JsonElement element, int depth, ref int nodes)
    {
        if (depth > MaxDepth || ++nodes > MaxNodes) throw new FormatException("Превышены ограничения структуры проекта.");
        if (element.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                string key;
                try { key = property.Name; }
                catch (InvalidOperationException ex) { throw new FormatException("Недопустимый символ в имени поля проекта.", ex); }
                if (!keys.Add(key)) throw new FormatException("Повторяющийся ключ в проекте.");
                Validate(property.Value, depth + 1, ref nodes);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in element.EnumerateArray()) Validate(value, depth + 1, ref nodes);
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            try { _ = element.GetString(); }
            catch (InvalidOperationException ex) { throw new FormatException("Недопустимый символ в значении проекта.", ex); }
        }
        else if (element.ValueKind == JsonValueKind.Number)
        {
            if (!element.TryGetDouble(out var number) || !double.IsFinite(number) || double.IsSubnormal(number))
                throw new FormatException("Число проекта вне представимого диапазона.");
            if (number == 0)
            {
                var raw = element.GetRawText();
                var marker = raw.IndexOfAny(['e', 'E']);
                var significand = marker < 0 ? raw : raw[..marker];
                if (significand.Any(d => d is >= '1' and <= '9'))
                    throw new FormatException("Число проекта слишком мало для надёжного чтения.");
            }
        }
    }
}
