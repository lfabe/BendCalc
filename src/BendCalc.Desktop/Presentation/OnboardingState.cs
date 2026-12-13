using System.IO;
using System.Security;

namespace BendCalc.Desktop.Presentation;

/// <summary>The marker stores one bit, not tutorial input, telemetry, or a project.</summary>
internal sealed class OnboardingState
{
    private readonly string? marker;

    public OnboardingState(string? directory = null)
    {
        if (directory is null)
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(profile)) return;
            directory = Path.Combine(profile, "BendCalc");
        }
        if (Path.IsPathFullyQualified(directory)) marker = Path.Combine(directory, "onboarding-bracket.seen");
    }

    public bool HasSeen => File.Exists(marker);

    public bool TryRemember()
    {
        if (marker is null) return false;
        try
        {
            if (HasSeen) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            using var created = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            return true;
        }
        catch (IOException) { return HasSeen; }
        catch (UnauthorizedAccessException) { return false; }
        catch (SecurityException) { return false; }
    }
}
