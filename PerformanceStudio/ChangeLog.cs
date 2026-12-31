using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PerformanceStudio;

internal enum StartupPlace { UserRun, UserFolder }
internal enum ChangeStatus { Pending, Applied, UndoPending, Undone, NotApplied, Conflict }
internal sealed record ChangeRecord(Guid Id, DateTime TimeUtc, StartupPlace Place, string Name, StartupTarget Target, byte[]? Before, byte[] After, ChangeStatus Status);
internal sealed record ChangePreview(StartupPlace Place, string Name, StartupTarget Target, byte[]? Before, string Summary);
internal sealed record ChangeHistory(IReadOnlyList<ChangeRecord> Records, string? Error);
internal sealed record ChangeResult(bool Ok, string Message, ChangeRecord? Record = null);
internal sealed class ChangeRefusedException(string message) : Exception(message);

internal interface IStartupStore
{
    bool Exists(StartupPlace place, string name);
    StartupTarget Target(StartupPlace place, string name);
    byte[]? Read(StartupPlace place, string name);
    // Writes only if the setting still equals expected and confirm agrees, as one step. False means nothing was written.
    bool Write(StartupPlace place, string name, byte[]? expected, byte[]? value, Func<bool> confirm);
}

// Saved before and after every step, so an interrupted change can be identified later.
// A log that cannot be read is never overwritten, and no change is allowed until it is resolved.
internal sealed class ChangeLog(string path)
{
    public const int MaxRecords = 200, MaxBytes = 1 << 20;
    private sealed record Document(int Version, ChangeRecord[] Records);
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(null, allowIntegerValues: false) }
    };

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PerformanceStudio", "changes.json");

    public List<ChangeRecord> Load()
    {
        if (!File.Exists(path)) return [];
        try
        {
            if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("too large");
            var document = JsonSerializer.Deserialize<Document>(File.ReadAllBytes(path), Json);
            if (document is not { Version: 2, Records: { } records } || records.Length > MaxRecords || records.Any(r => !Valid(r))
                || records.Select(r => r.Id).Distinct().Count() != records.Length) throw new InvalidDataException("unexpected content");
            return [.. records];
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            throw new ChangeRefusedException("The change log is damaged, so changes and undo are off. The file was left as it is.");
        }
    }

    public void Save(List<ChangeRecord> records)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, new Document(2, [.. records]), Json);
            file.Flush(true);
        }
        File.Move(temporary, path, true);
    }

    // Only finished entries may be dropped. Anything that can still be undone is kept.
    public static void MakeRoom(List<ChangeRecord> records)
    {
        while (records.Count >= MaxRecords)
        {
            int oldest = records.FindIndex(r => r.Status is ChangeStatus.Undone or ChangeStatus.NotApplied or ChangeStatus.Conflict);
            if (oldest < 0) throw new ChangeRefusedException("The change log is full. Undo a change first.");
            records.RemoveAt(oldest);
        }
    }

    public static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && !name.Any(char.IsControl);

    private static bool Valid(ChangeRecord? r) => r != null && r.Id != Guid.Empty && Enum.IsDefined(r.Place) && Enum.IsDefined(r.Status) && ValidName(r.Name)
        && r.Target is { Command: { Length: > 0 and <= 8192 }, App: { Length: > 0 } }
        && r.Before is null or { Length: 12 } && r!.After is { Length: 12 } && OptimizeLogic.Approved(r.After) == StartupState.Off
        && OptimizeLogic.Approved(r.Before) == StartupState.On;
}
