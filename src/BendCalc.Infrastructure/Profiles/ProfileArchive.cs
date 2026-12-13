using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BendCalc.Infrastructure.Projects;

namespace BendCalc.Infrastructure.Profiles;

public enum ProfileEvidence { Demonstration, User, Experimental, EnterpriseApproved }
public sealed record ProfileScope(string Material, string State, string Section, string Machine, string Tool,
                                  string Technology, string Orientation);
public enum ProfileInterpolation { ExactOnly, LinearBetweenRecordedNodes }
public sealed record ProfileTrialGeometry(decimal OutsideAMm, decimal OutsideBMm, decimal InsideRadiusMm,
    bool ExcludesAllowances, decimal? LengthUncertaintyMm = null);
public sealed record ProfileTrial(string Id, decimal TurnDegrees, decimal ThicknessMm, decimal MeasuredLengthMm,
    ProfileTrialGeometry? Geometry = null);
public sealed record TrialGroup(decimal TurnDegrees, decimal ThicknessMm, decimal OutsideAMm, decimal OutsideBMm,
    decimal InsideRadiusMm, int Count, decimal MinimumMeasuredLengthMm, decimal MaximumMeasuredLengthMm)
{
    public decimal SpreadMm => MaximumMeasuredLengthMm - MinimumMeasuredLengthMm;
}
public sealed record ProfileWindow(decimal MinTurnDegrees, decimal MaxTurnDegrees, decimal MinThicknessMm, decimal MaxThicknessMm)
{
    public bool Contains(decimal turn, decimal thickness) =>
        turn >= MinTurnDegrees && turn <= MaxTurnDegrees && thickness >= MinThicknessMm && thickness <= MaxThicknessMm;
}
public sealed record ProfileDraft(string Title, string MethodId, string MethodVersion, ProfileScope Scope,
    string Source, DateOnly RecordedOn, ProfileEvidence Evidence, string ApprovalReference,
    IReadOnlyDictionary<string, decimal> Parameters, IReadOnlyList<ProfileTrial> Trials, ProfileWindow? Window = null,
    string Author = "", ProfileInterpolation Interpolation = ProfileInterpolation.ExactOnly,
    decimal? PunchRadiusMm = null, decimal? DieOpeningMm = null);
public sealed record ProfileRevision(Guid Id, int Version, ProfileDraft Draft, string Fingerprint);

/// <summary>Immutable, version-addressed profile records. No status is promoted from calculations.</summary>
public sealed class ProfileArchive
{
    public const int MaxTrials = 8_000;
    private const int MaxVersion = 100_000;
    private readonly string _directory;
    private readonly ProjectStore _store = new();
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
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

    public ProfileRevision Append(Guid id, int expectedVersion, string expectedFingerprint, ProfileDraft draft, bool reaffirmEvidence = false)
    {
        if (expectedVersion < 1 || expectedVersion >= MaxVersion) throw new ArgumentOutOfRangeException(nameof(expectedVersion));
        var clean = Validate(draft);
        var prior = OpenPinned(id, expectedVersion, expectedFingerprint);
        if (Confirmed(clean.Evidence) && !reaffirmEvidence)
            throw new ArgumentException("Для новой версии необходимо отдельно подтвердить статус либо сохранить пользовательский черновик.");
        if (Versions(id).LastOrDefault() != expectedVersion)
            throw new ProjectConflictException("Появилась новая версия профиля. Откройте её перед изменениями.");
        // Competing writes based on the same version target the same filename; ProjectStore rejects overwrite.
        return SaveNew(FileFor(id, expectedVersion+1), prior.Id, expectedVersion+1, clean);
    }

    public ProfileRevision OpenPinned(Guid id, int version, string expectedFingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedFingerprint);
        var record=Open(id,version);
        if(!StringComparer.Ordinal.Equals(record.Fingerprint,expectedFingerprint))
            throw new ProjectConflictException("Запись этой версии изменилась после открытия. Сверьте данные и источник ещё раз.");
        return record;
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

    public IReadOnlyList<Guid> Ids()
    {
        if (!Directory.Exists(_directory)) return [];
        return Directory.EnumerateFiles(_directory,"profile-*-v*.bcproj")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n=>n is { Length:48 }&&n.StartsWith("profile-",StringComparison.Ordinal)&&n.AsSpan(40,2).SequenceEqual("-v"))
            .Select(n=>Guid.TryParseExact(n!.AsSpan(8,32),"N",out var id)? id:Guid.Empty)
            .Where(id=>id!=Guid.Empty).Distinct()
            .Where(id=>Versions(id).Count>0).Order().ToArray();
    }

    public static ProfileDraft AsUserRevision(ProfileRevision prior)
    {
        ArgumentNullException.ThrowIfNull(prior);
        return prior.Draft with { Evidence = ProfileEvidence.User, ApprovalReference = "" };
    }

    /// <summary>Replicate length spread for identical signed bends, never across dissimilar samples.</summary>
    public static IReadOnlyList<TrialGroup> TrialGroups(ProfileRevision profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var trials = Validate(profile.Draft).Trials;
        return trials.Where(t=>t.Geometry is { ExcludesAllowances:true }).GroupBy(t=>
            (t.TurnDegrees,t.ThicknessMm,t.Geometry!.OutsideAMm,t.Geometry.OutsideBMm,t.Geometry.InsideRadiusMm))
            .Select(g=>new TrialGroup(g.Key.TurnDegrees,g.Key.ThicknessMm,g.Key.OutsideAMm,g.Key.OutsideBMm,g.Key.InsideRadiusMm,
                g.Count(),g.Min(t=>t.MeasuredLengthMm),g.Max(t=>t.MeasuredLengthMm)))
            .OrderBy(g=>g.TurnDegrees).ThenBy(g=>g.ThicknessMm).ThenBy(g=>g.OutsideAMm).ThenBy(g=>g.OutsideBMm)
            .ThenBy(g=>g.InsideRadiusMm).ToArray();
    }

    public bool CanApply(ProfileRevision profile, ProfileScope requested, string methodId, string methodVersion) =>
        profile.Draft.Scope == requested && StringComparer.Ordinal.Equals(profile.Draft.MethodId,methodId) &&
        StringComparer.Ordinal.Equals(profile.Draft.MethodVersion,methodVersion);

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
        if (draft.RecordedOn == default || !Enum.IsDefined(draft.Evidence) || !Enum.IsDefined(draft.Interpolation) ||
            draft.PunchRadiusMm is <0 or >1_000_000m || draft.DieOpeningMm is <=0 or >1_000_000m ||
            draft.Parameters.Count > 128 || draft.Trials.Count > MaxTrials || draft.Parameters.Count + draft.Trials.Count == 0)
            throw new ArgumentException("Неполная запись профиля.");
        Optional(draft.Author,"автор"); Optional(draft.ApprovalReference,"основание статуса");
        if (Confirmed(draft.Evidence))
        {
            Required(draft.Author,"автор"); Required(draft.ApprovalReference,"основание статуса");
            if (draft.Trials.Count < 2 || draft.Window is null)
                throw new ArgumentException("Для подтверждённого профиля нужна область и не менее двух полных замеров.");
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
            if (!ids.Add(trial.Id) || trial.TurnDegrees is <=-180 or 0 or >=180 || trial.ThicknessMm <=0 || trial.MeasuredLengthMm <=0)
                throw new ArgumentException("Повторный или недопустимый замер профиля.");
            if (trial.Geometry is { } shape &&
                (shape.OutsideAMm <=0 || shape.OutsideBMm <=0 || shape.InsideRadiusMm <0 || shape.LengthUncertaintyMm <0))
                throw new ArgumentException("Некорректные наружные полки, внутренний радиус или погрешность замера.");
            if (Confirmed(draft.Evidence) && (trial.Geometry is not { ExcludesAllowances:true } ||
                !draft.Window!.Contains(Math.Abs(trial.TurnDegrees),trial.ThicknessMm)))
                throw new ArgumentException("Подтверждённая запись требует полных замеров без припусков в заявленной области.");

        }
        return draft with { Parameters = new ReadOnlyDictionary<string,decimal>(parameters), Trials = Array.AsReadOnly(draft.Trials.ToArray()) };
    }
    private static bool Confirmed(ProfileEvidence evidence) =>
        evidence is ProfileEvidence.Experimental or ProfileEvidence.EnterpriseApproved;
    private static void Optional(string? value,string name)
    {
        if(value is null || value.Length>512 || value.Any(char.IsControl))
            throw new ArgumentException($"Некорректное поле: {name}.");
    }
    private static void Required(string? value,string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length>512 || value.Any(char.IsControl))
            throw new ArgumentException($"Не заполнено или некорректно поле: {name}.");
    }

    private sealed record StoredProfile(int Version,ProfileDraft Draft);
}
