using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BendCalc.Infrastructure.Projects;

namespace BendCalc.Infrastructure.Profiles;

public enum ProfileEvidence { Demonstration, User, Experimental, EnterpriseApproved }
public sealed record ProfileScope(string Material, string State, string Section, string Machine, string Tool,
                                  string Technology, string Orientation);
public sealed record ProfileTrial(string Id, decimal TurnDegrees, decimal ThicknessMm, decimal MeasuredLengthMm);
public sealed record ProfileWindow(decimal MinTurnDegrees, decimal MaxTurnDegrees, decimal MinThicknessMm, decimal MaxThicknessMm)
{
    public bool Contains(decimal turn, decimal thickness) =>
        turn >= MinTurnDegrees && turn <= MaxTurnDegrees && thickness >= MinThicknessMm && thickness <= MaxThicknessMm;
}
public sealed record ProfileDraft(string Title, string MethodId, string MethodVersion, ProfileScope Scope,
    string Source, DateOnly RecordedOn, ProfileEvidence Evidence, string ApprovalReference,
    IReadOnlyDictionary<string, decimal> Parameters, IReadOnlyList<ProfileTrial> Trials, ProfileWindow? Window = null);
public sealed record ProfileRevision(Guid Id, int Version, ProfileDraft Draft, string Fingerprint);

/// <summary>Immutable, version-addressed profile records. No status is promoted from calculations.</summary>
public sealed class ProfileArchive
{
    private const int MaxVersion = 100_000;
    private readonly string _directory;
    private readonly ProjectStore _store = new();
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public ProfileArchive(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (directory.StartsWith(@"\\",StringComparison.Ordinal) || directory.StartsWith("//",StringComparison.Ordinal))
            throw new ArgumentException("Для профилей нужен локальный каталог.",nameof(directory));
        _directory = Path.GetFullPath(directory);
    }

    public ProfileRevision Create(Guid id, ProfileDraft draft)
    {
        var path = FileFor(id, 1);
        var clean = Validate(draft);
        Directory.CreateDirectory(_directory);
        return SaveNew(path, id, 1, clean);
    }

    public ProfileRevision Append(Guid id, int expectedVersion, ProfileDraft draft)
    {
        if (expectedVersion < 1 || expectedVersion >= MaxVersion) throw new ArgumentOutOfRangeException(nameof(expectedVersion));
        var clean = Validate(draft);
        var prior = Open(id, expectedVersion);
        if (Versions(id).LastOrDefault() != expectedVersion)
            throw new ProjectConflictException("Появилась новая версия профиля. Откройте её перед изменениями.");
        // Competing writes based on the same version target the same filename; ProjectStore rejects overwrite.
        return SaveNew(FileFor(id, expectedVersion+1), prior.Id, expectedVersion+1, clean);
    }

    public ProfileRevision Open(Guid id, int version)
    {
        var envelope = _store.Open(FileFor(id,version));
        if (envelope.ProjectId != id) throw new FormatException("Идентификатор профиля не соответствует имени файла.");
        try
        {
            var file = envelope.Data.Deserialize<StoredProfile>(Json) ?? throw new FormatException("Неверная запись профиля.");
            if (file.Version != version) throw new FormatException("Версия профиля не соответствует имени файла.");
            return new(id,version,Validate(file.Draft),envelope.Fingerprint);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new FormatException("Несогласованные данные профиля.",ex);
        }
    }

    public IReadOnlyList<int> Versions(Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("Пустой идентификатор профиля.",nameof(id));
        if (!Directory.Exists(_directory)) return [];
        var prefix = "profile-" + id.ToString("N") + "-v";
        return Directory.EnumerateFiles(_directory,prefix+"*.bcproj")
            .Select(Path.GetFileNameWithoutExtension).Where(n=>n is not null && n.StartsWith(prefix,StringComparison.Ordinal))
            .Select(n=>int.TryParse(n!.AsSpan(prefix.Length),NumberStyles.None,CultureInfo.InvariantCulture,out var v) &&
                v is >=1 and <=MaxVersion && n==prefix+v.ToString("D6",CultureInfo.InvariantCulture)?v:0)
            .Where(v=>v!=0).Order().ToArray();
    }

    public bool CanApply(ProfileRevision profile, ProfileScope requested, string methodId, string methodVersion) =>
        profile.Draft.Scope == requested && StringComparer.Ordinal.Equals(profile.Draft.MethodId,methodId) &&
        StringComparer.Ordinal.Equals(profile.Draft.MethodVersion,methodVersion);

    public bool CanApplyAt(ProfileRevision profile, ProfileScope requested, string methodId, string methodVersion,
                           decimal turnDegrees, decimal thicknessMm) =>
        CanApply(profile,requested,methodId,methodVersion) && profile.Draft.Window?.Contains(Math.Abs(turnDegrees),thicknessMm) == true;

    private ProfileRevision SaveNew(string path,Guid id,int version, ProfileDraft clean)
    {
        var saved = _store.Create(path,id,JsonSerializer.SerializeToElement(new StoredProfile(version,clean),Json));
        return new(id,version,clean,saved.Fingerprint);
    }
    private string FileFor(Guid id,int version)
    {
        if (id==Guid.Empty || version is <1 or >MaxVersion) throw new ArgumentException("Неверный идентификатор или версия профиля.");
        return Path.Combine(_directory,"profile-"+id.ToString("N")+"-v"+version.ToString("D6",CultureInfo.InvariantCulture)+".bcproj");
    }

    private static ProfileDraft Validate(ProfileDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(draft.Scope);
        ArgumentNullException.ThrowIfNull(draft.Parameters);
        ArgumentNullException.ThrowIfNull(draft.Trials);
        Required(draft.Title,"название"); Required(draft.MethodId,"методика"); Required(draft.MethodVersion,"версия методики");
        Required(draft.Scope.Material,"материал"); Required(draft.Scope.State,"состояние"); Required(draft.Scope.Section,"сечение");
        Required(draft.Scope.Machine,"станок"); Required(draft.Scope.Tool,"инструмент"); Required(draft.Scope.Technology,"технология");
        Required(draft.Scope.Orientation,"ориентация"); Required(draft.Source,"источник");
        if (draft.RecordedOn == default || !Enum.IsDefined(draft.Evidence) ||
            draft.Parameters.Count > 128 || draft.Trials.Count > 10_000 || draft.Parameters.Count + draft.Trials.Count == 0)
            throw new ArgumentException("Неполная запись профиля.");
        if (draft.Evidence is ProfileEvidence.Experimental or ProfileEvidence.EnterpriseApproved)
        {
            Required(draft.ApprovalReference,"основание статуса");
            if (draft.Trials.Count < 2 || draft.Window is null)
                throw new ArgumentException("Для подтверждённого профиля нужна область и не менее двух явно записанных замеров.");
        }
        if (draft.Window is { } window && (window.MinTurnDegrees <= 0 || window.MaxTurnDegrees >= 180 ||
            window.MaxTurnDegrees < window.MinTurnDegrees || window.MinThicknessMm <= 0 || window.MaxThicknessMm < window.MinThicknessMm))
            throw new ArgumentException("Неверная область применимости профиля.");
        var parameters = new SortedDictionary<string,decimal>(StringComparer.Ordinal);
        foreach (var pair in draft.Parameters)
        {
            Required(pair.Key,"параметр");
            if (pair.Value is < -1_000_000_000_000m or > 1_000_000_000_000m || !parameters.TryAdd(pair.Key,pair.Value))
                throw new ArgumentException("Недопустимый параметр профиля.");
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trial in draft.Trials)
        {
            ArgumentNullException.ThrowIfNull(trial);
            Required(trial.Id,"замер");
            if (!ids.Add(trial.Id) || trial.TurnDegrees is <=0 or >=180 || trial.ThicknessMm <=0 || trial.MeasuredLengthMm <=0)
                throw new ArgumentException("Повторный или недопустимый замер профиля.");
        }
        return draft with { Parameters = new ReadOnlyDictionary<string,decimal>(parameters), Trials = Array.AsReadOnly(draft.Trials.ToArray()) };
    }
    private static void Required(string? value,string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length>512 || value.Any(char.IsControl))
            throw new ArgumentException($"Не заполнено или некорректно поле: {name}.");
    }

    private sealed record StoredProfile(int Version,ProfileDraft Draft);
}
