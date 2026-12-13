using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BendCalc.Calculations;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Projects;

namespace BendCalc.Desktop.Presentation;

public sealed class UnverifiedBackupException(ProjectSnapshot candidate) : FormatException(
    "Основной файл отсутствует или повреждён. Происхождение резервной копии не подтверждено. " +
    $"Проект {candidate.ProjectId}, ревизия {candidate.Revision}.")
{
    public string Fingerprint { get; } = candidate.Fingerprint;
}

public sealed class ArchiveException(string message, string archive, bool canRecalculate) : FormatException(message)
{
    public string Archive { get; } = archive;
    public bool CanRecalculate { get; } = canRecalculate;
}

/// <summary>ProjectStore owns schema migration, locking, conflict detection and atomic replacement.</summary>
public sealed partial class Workspace
{
    private const string DesktopFormat = "BendCalc.Workspace/1";
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, MaxDepth = 24,
        PropertyNameCaseInsensitive = false, NumberHandling = JsonNumberHandling.Strict
    };
    private sealed record FileData(string FormatId, string LengthUnit, string InputAngles, WorkspaceData Draft,
        JsonElement Archive);
    private string? path;
    private ProjectSnapshot? snapshot;
    public bool NeedsNewPath => path is null || snapshot is null || snapshot.SourceSchemaVersion != ProjectStore.CurrentSchemaVersion;

    public void NewDocument()
    {
        ClearDxfSession();
        state = WorkspaceData.Initial();
        path = null;
        snapshot = null;
        saved = state;
        Cutting.Attach(state.Cut, force: true);
        Batch.Attach(state.Batch, newDocument: true);
        undo.Clear();
        redo.Clear();
        Refresh();
    }

    public void Open(string file, bool backup = false, bool recalculate = false, string? approvedBackup = null)
    {
        var read = backup ? store.ReadBackup(file) : store.Open(file);
        if (backup && read.BackupIdentityVerified != true &&
            !string.Equals(approvedBackup, read.Fingerprint, StringComparison.Ordinal))
            throw new UnverifiedBackupException(read);
        FileData data;
        try
        {
            data = read.Data.Deserialize<FileData>(Format) ?? throw Invalid();
            Validate(data);
        }
        catch (JsonException ex) { throw new FormatException("Структура черновика не соответствует рабочему месту.", ex); }
        var trial = new Workspace(engine, store) { state = data.Draft };
        trial.Refresh();
        var verified = trial.Audit();
        // Recalculation can repair derived values, not a missing or reassigned source.
        // In particular a lost batch pointer must not turn a stale quantity into a
        // confirmed manual demand. This check also runs for backup/copy recovery.
        if (!SameOrderOrigins(data.Archive, verified))
            throw new ArchiveException("BC-013. Происхождение строк раскроя не подтверждено. " +
                "Проверьте предыдущую копию проекта. Пересчёт не восстанавливает связь с ведомостью.",
                ArchiveText(data.Archive), false);
        if (!recalculate && !JsonElement.DeepEquals(data.Archive, verified))
            throw new ArchiveException("BC-013. Сохранённые результаты не совпали с новым расчётом.",
                ArchiveText(data.Archive), true);
        ClearDxfSession();
        state = data.Draft;
        saved = backup || recalculate ? null : state;
        path = backup || recalculate ? null : file;
        snapshot = backup || recalculate ? null : read;
        Cutting.Attach(state.Cut, force: true);
        Batch.Attach(state.Batch, newDocument: true);
        undo.Clear();
        redo.Clear();
        Refresh();
    }

    public void Save()
    {
        if (NeedsNewPath) throw new InvalidOperationException("Выберите новое имя проекта.");
        snapshot = store.Save(path!, snapshot!, Data());
        saved = state;
        HeaderChanged();
    }

    public void SaveAs(string file)
    {
        var result = snapshot?.SourceSchemaVersion == 1 && !IsDirty
            ? store.SaveMigratedCopy(file, snapshot)
            : store.Create(file, Guid.NewGuid(), Data());
        snapshot = result;
        path = file;
        saved = state;
        HeaderChanged();
        Changed(nameof(NeedsNewPath));
    }

    private JsonElement Data() => JsonSerializer.SerializeToElement(
        new FileData(DesktopFormat, "mm", "deg", state, Audit()), Format);

    private JsonElement Audit()
    {
        var tools = state.Tools.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x =>
        {
            var card = Methods.Single(m => m.Id == x.Key);
            return (card, result: MethodPresenter.Run(card, x.Value));
        }).ToArray();
        var archive = new Dictionary<string, object>
        {
        ["geometry"] = new
        {
            status = Drawing.Status, lengthMm = Drawing.Model?.Length, includedMm = Drawing.Model?.IncludedLength,
            straightMm = Drawing.Model?.StraightLength, arcMm = Drawing.Model?.ArcLength,
            issues = Drawing.Diagnostics
        },
        ["methods"] = tools.Select(tool =>
        {
            var (card, result) = tool;
            return new
            {
                card.Id, card.Version, Source = result.ResolvedSource ?? card.Source, result.Status, result.IsExample,
                values = result.Values.Select(v => new { v.Label, Number = v.DecimalValue is decimal exact ? (object)exact : v.Number, v.Unit }), issues = result.Diagnostics
            };
        })
        };
        if (state.Presentation is { } format)
        {
            OutputReading? L(double? x) => x is double n ? format.Length(n) : null;
            OutputReading? M(double? x) => x is double n ? format.Mass(n) : null;
            OutputReading? A(double? x) => x is double n ? format.Area(n) : null;
            // Exact values remain in the independent engineering sections. Batch rows
            // share one format, so store their text by row ID without duplicating full DTOs.
            archive["display"] = new
            {
                format, axis = L(Drawing.Model?.Length), included = L(Drawing.Model?.IncludedLength),
                blank = L(Blank.Result?.BlankLengthMm), area = A(Blank.Result?.SectionAreaMm2),
                productMass = M(Blank.Result?.ProductMassKg), blankMass = M(Blank.Result?.BlankMassKg),
                methods = tools.Select(t => new { t.card.Id, values = t.result.Values.Select(v => v.Reading(format)) }),
                spatial = new { axis = L(Spatial.Geometry?.TotalLengthMm), blank = L(Spatial.Stock?.BlankLengthMm),
                    area = A(Spatial.Stock?.SectionAreaMm2), productMass = M(Spatial.Stock?.ProductMassKg),
                    blankMass = M(Spatial.Stock?.BlankMassKg) },
                rows = Batch.Rows.Select(row => new
                {
                    row.Uid, blank = L(row.Blank?.BlankLengthMm)?.RoundedText,
                    mass = M(row.Blank?.BlankMassKg)?.RoundedText
                })
            };
        }
        if (state.Tube != null)
        {
            var tube = Spatial.Geometry;
            var stock = Spatial.Stock;
            archive["spatial"] = new
            {
                method = TubeWorkspace.Method, version = TubeDraft.CurrentVersion, status = Spatial.Status,
                tube?.TotalLengthMm, tube?.Clearance, tube?.Segments, stock?.SectionAreaMm2, stock?.BlankLengthMm,
                stock?.ProductMassKg, stock?.BlankMassKg, stock?.AllowanceTotalMm, Spatial.Notices
            };
        }
        if (state.Blank is not null)
        {
            var r = Blank.Result;
            archive["blank"] = new
            {
                Blank.Method.Id, Blank.Method.Version, Blank.Status, r?.GeometricLengthMm, r?.IncludedLengthMm,
                r?.AllowanceTotalMm, r?.TechnicalCorrectionMm, r?.BlankLengthMm, r?.SectionAreaMm2, r?.ProductMassKg,
                r?.BlankMassKg, r?.MassBasis, Blank.Notices
            };
        }
        if (state.Batch is not null)
            archive["batch"] = Batch.Rows.Select(r => new { r.Uid, r.Status, length = r.Drawing.Model?.Length,
                blank = r.Blank?.BlankLengthMm, mass = r.Blank?.BlankMassKg, diagnostics = r.Details });
        if (state.Cut is { Demands.Length: > 0 } cut)
        {
            // Verify the managed snapshots as well as the computed rows on reopen. A plan
            // itself is not archived as current; changing the job always requires a new solve.
            var managed = cut.Demands.Where(d => d.Origin?.Batch != null);
            // Every populated order needs a stamp, including entirely manual ones.
            // Keep membership independent from recomputable linked-row quantities:
            // those are rechecked individually and block solving if no longer current.
            var origins = cut.Demands.Select((d, index) =>
                new { index, d.Origin, manual = d.Origin?.Batch == null ? d : null });
            archive["batchCut"] = new
            {
                cut.Version,
                count = Cutting.Demands.Count(d => d.IsLinked),
                stale = Cutting.Demands.Count(d => d.IsStale),
                originsHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(origins, Format))),
                dependencyHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(managed, Format)))
            };
        }
        return JsonSerializer.SerializeToElement(archive, Format);
    }

    private static bool SameOrderOrigins(JsonElement prior, JsonElement actual)
    {
        bool a = prior.TryGetProperty("batchCut", out var previous);
        bool b = actual.TryGetProperty("batchCut", out var current);
        if (!a || !b) return !a && !b;
        if (previous.ValueKind != JsonValueKind.Object || current.ValueKind != JsonValueKind.Object) return false;
        foreach (var key in new[] { "version", "count", "originsHash" })
            if (!previous.TryGetProperty(key, out var former) ||
                !current.TryGetProperty(key, out var restored) || !JsonElement.DeepEquals(former, restored)) return false;
        return previous.TryGetProperty("dependencyHash", out var check) && check.ValueKind == JsonValueKind.String &&
            check.GetString() is { Length: 64 } value && value.All(Uri.IsHexDigit);
    }

    private static string ArchiveText(JsonElement archive)
    {
        string json = archive.GetRawText();
        return json.Length <= 6000 ? json : json[..6000] + "…";
    }

    private static FormatException Invalid() => new("Неподдерживаемые или повреждённые параметры проекта.");

    private void Validate(FileData file)
    {
        if (file.FormatId != DesktopFormat || file.LengthUnit != "mm" || file.InputAngles != "deg" ||
            file.Archive.ValueKind != JsonValueKind.Object) throw Invalid();
        var draft = file.Draft;
        try { draft.Presentation?.Validate(); }
        catch (ArgumentException ex) { throw new FormatException("Повреждены настройки формата результатов.", ex); }
        if (draft.Identity != null) ValidateIdentity(draft.Identity);
        if (draft.Tube != null && draft.Tube.Version != TubeDraft.CurrentVersion)
            throw new ArchiveException("BC-016. Версия пространственной геометрии не поддерживается.",
                ArchiveText(file.Archive), false);
        draft.Tube?.Validate();
        draft.Cut?.Validate();
        draft.Blank?.Validate();
        static bool Ok(string? value, int limit = 64) => value != null && value.Length <= limit &&
            !value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'));
        ArchiveException Incompatible() => new("BC-016. Версия шаблона или методики не поддерживается. Только архив.",
            ArchiveText(file.Archive), false);
        void ValidatePart(PartDraft part)
        {
            var p = part.Placement;
            if (part.Source != null)
            {
                if (part.Id != null) throw Invalid();
                part.Source.Validate();
            }
            if (!Enum.IsDefined(part.Section) || p.Count != 6 || part.Links.IsDefault ||
                new[] { "size", "height", "orientation", "x", "y", "heading" }.Any(k => !p.TryGetValue(k, out var v) || !Ok(v)))
                throw Invalid();
            if (part.Id is not null)
            {
                var form = Catalog.SingleOrDefault(t => t.Id == part.Id && t.Version == part.Version) ?? throw Incompatible();
                var layout = form.Layouts.SingleOrDefault(l => l.Basis == part.Basis && l.Variant == part.Variant) ?? throw Invalid();
                if (!part.Links.IsEmpty || part.Closed || part.Parameters.Count != layout.Fields.Count ||
                    layout.Fields.Any(f => f.Keys.Count(part.Parameters.ContainsKey) != 1) ||
                    part.Parameters.Values.Any(v => !Ok(v))) throw Invalid();
            }
            else
            {
                if (part.Version != "1.0.0") throw Incompatible();
                var ids = new HashSet<string>();
                if (part.Variant != null || part.Basis != "tangent" || part.Parameters.Count != 0 ||
                    part.Links.Length > GeometryBuilder.MaxElements) throw Invalid();
                foreach (var row in part.Links)
                    if (row == null || !Ok(row.Id, 16) || row.Id.Length < 2 ||
                        row.Id[0] != (row.Sweep == null ? 'S' : 'A') || !row.Id[1..].All(char.IsAsciiDigit) ||
                        !ids.Add(row.Id) || !Ok(row.Label, 80) || !Ok(row.Size) ||
                        (row.Sweep != null && !Ok(row.Sweep)) || !Enum.IsDefined(row.Basis)) throw Invalid();
            }
        }
        ValidatePart(draft.Part);
        draft.Batch?.Validate(ValidatePart);
        if (!Methods.Any(x => x.Id == draft.SelectedTool)) throw Incompatible();
        foreach (var (id, item) in draft.Tools)
        {
            if (item == null) throw Invalid();
            if (item.Identity != null) ValidateIdentity(item.Identity);
            var card = Methods.SingleOrDefault(m => m.Id == id && m.Version == item.Version) ?? throw Incompatible();
            var fields = MethodPresenter.Fields(card);
            if (fields.Count != item.Inputs.Count || (item.Interpolate && card != CalculationMethods.Springback)
                || (item.WithoutAllowances && card != CalculationMethods.SheetInverse)
                || fields.Any(f => !item.Inputs.TryGetValue(f.Key, out var v) || !Ok(v, f.Limit)
                    || f.Options != null && !f.Options.Any(c => c.Key == v))) throw Invalid();
        }
    }
}
