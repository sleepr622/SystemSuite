using System.Text.RegularExpressions;

namespace PerformanceStudio;

internal enum StartupState { On, Off, Unknown }
// Committed is private memory Windows has promised the app. Ram is the part only this app is using in RAM now, or null if unknown.
internal sealed record AppMemory(string Name, int Count, long Committed, long? Ram);
internal sealed record MemoryTotals(long Used, long Total, long Cache, long Committed, long Limit);
// Place and Key are set only for current-user entries. App is set only for verified, approved apps, the only ones this app can switch.
internal sealed record StartupEntry(string Name, string Source, StartupState State, StartupPlace? Place = null, string? Key = null, string? App = null);
internal sealed record OptionalApp(string Name, string Family, string Purpose);

// Rules for the Optimize page. Nothing here reads or changes Windows.
internal static class OptimizeLogic
{
    // Candidates only: useful to some people, and Windows runs without them. Shown when installed.
    public static readonly OptionalApp[] Candidates =
    [
        new("Clipchamp", "Clipchamp.Clipchamp_yxz26nhyzhsrt", "Video editor"),
        new("Feedback Hub", "Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe", "Sends feedback to Microsoft"),
        new("Get Help", "Microsoft.GetHelp_8wekyb3d8bbwe", "Microsoft support app; some troubleshooters open it"),
        new("LinkedIn", "7EE7776C.LinkedInforWindows_w1wdnht996qgy", "LinkedIn app"),
        new("Media Player", "Microsoft.ZuneMusic_8wekyb3d8bbwe", "Plays music and video"),
        new("Microsoft News", "Microsoft.BingNews_8wekyb3d8bbwe", "News headlines"),
        new("Microsoft Teams", "MSTeams_8wekyb3d8bbwe", "Chat and meetings"),
        new("Microsoft To Do", "Microsoft.Todos_8wekyb3d8bbwe", "Task lists"),
        new("Outlook", "Microsoft.OutlookForWindows_8wekyb3d8bbwe", "Mail and calendar"),
        new("Phone Link", "Microsoft.YourPhone_8wekyb3d8bbwe", "Connects your phone to this PC"),
        new("Power Automate", "Microsoft.PowerAutomateDesktop_8wekyb3d8bbwe", "Automates repeated tasks"),
        new("Quick Assist", "MicrosoftCorporationII.QuickAssist_8wekyb3d8bbwe", "Remote help"),
        new("Solitaire Collection", "Microsoft.MicrosoftSolitaireCollection_8wekyb3d8bbwe", "Card games"),
        new("Sound Recorder", "Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe", "Records audio"),
        new("Weather", "Microsoft.BingWeather_8wekyb3d8bbwe", "Weather forecasts")
    ];

    public static AppMemory[] Group(IEnumerable<(string Name, long Committed, long? Ram)> processes, int take) => processes
        .Where(p => p.Committed >= 0 && !string.IsNullOrWhiteSpace(p.Name))
        .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        .Select(g => new AppMemory(g.First().Name, g.Count(), g.Sum(p => p.Committed), g.Any(p => p.Ram == null) ? null : g.Sum(p => p.Ram)))
        .OrderByDescending(a => a.Ram ?? -1).ThenByDescending(a => a.Committed).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
        .Take(take).ToArray();

    // Observed Windows behavior, not a documented format: an even first byte is on, an odd one is off,
    // and an entry without a record has never been switched off.
    public static StartupState Approved(object? value) => value switch
    {
        null => StartupState.On,
        byte[] { Length: > 0 } b when b[0] <= 7 => (b[0] & 1) == 0 ? StartupState.On : StartupState.Off,
        _ => StartupState.Unknown
    };

    // Windows.ApplicationModel.StartupTaskState values.
    public static StartupState Task(object? value) => value switch
    {
        0 or 1 or 3 => StartupState.Off,
        2 or 4 => StartupState.On,
        _ => StartupState.Unknown
    };

    public static string FriendlyName(string name)
    {
        if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return Regex.Replace(name, "_[0-9A-Fa-f]{32}$", "");
    }

    // Names are only hints, so these entries are kept rather than suggested.
    public static string? KeepReason(StartupEntry entry) =>
        entry.Source == "All users" && entry.Name.Equals("SecurityHealth", StringComparison.OrdinalIgnoreCase) ? "Keep: Windows Security"
        : entry.Name.Contains("Updater", StringComparison.OrdinalIgnoreCase) ? "Keep: updates apps"
        : entry.Name.StartsWith("RtkAud", StringComparison.OrdinalIgnoreCase) ? "Keep: sound driver helper"
        : null;

    public static bool CanTurnOff(StartupEntry entry) => entry is { State: StartupState.On, Place: not null, Key: not null, App: not null }
        && KeepReason(entry) == null && KeepReason(entry with { Name = entry.Key }) == null;

    public static string Advice(StartupEntry entry) => entry.State switch
    {
        StartupState.Off => "Already off",
        StartupState.Unknown => "Check in Task Manager",
        _ => KeepReason(entry) ?? (entry.App != null ? "Turn off if you don't need it at sign-in" : "Not verified. Check what it does first")
    };

    public static StartupEntry[] Sort(IEnumerable<StartupEntry> entries) => entries
        .OrderBy(e => e.State switch { StartupState.On => 0, StartupState.Unknown => 1, _ => 2 })
        .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    public static string MemoryAdvice(MemoryTotals m)
    {
        if (m.Total <= 0 || m.Limit <= 0) return "Memory totals are unavailable.";
        double commit = 100d * m.Committed / m.Limit, used = 100d * m.Used / m.Total;
        if (commit >= 90) return "Committed memory is close to its limit. Closing large apps or restarting frees some. Windows may also raise the limit by growing the page file.";
        if (used >= 90) return "Little RAM is available. Closing the largest apps you aren't using will help most.";
        if (commit >= 80) return "RAM is fine, but committed memory is getting high. Watch it when you open more large apps.";
        return "Memory looks healthy. A high RAM figure alone isn't a problem.";
    }

    public static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):F1} GiB" : $"{bytes / 1048576d:F0} MiB";
}
