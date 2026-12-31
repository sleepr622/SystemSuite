using System.IO;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PerformanceStudio;

// The only change this version knows: turn off one startup entry of the current user, and undo it.
internal sealed class StartupChanges(IStartupStore store, ChangeLog log)
{
    public ChangePreview Preview(StartupPlace place, string name)
    {
        if (!Enum.IsDefined(place) || !ChangeLog.ValidName(name)) throw new ChangeRefusedException("That startup entry isn't valid.");
        if (OptimizeLogic.KeepReason(new(name, "This user", StartupState.On)) is { } reason) throw new ChangeRefusedException($"{name} is protected. {reason}.");
        if (!store.Exists(place, name)) throw new ChangeRefusedException($"{name} was not found.");
        var before = store.Read(place, name);
        if (before is not (null or { Length: 12 }) || OptimizeLogic.Approved(before) == StartupState.Unknown) throw new ChangeRefusedException($"Windows stores {name} in a form this app doesn't recognize.");
        if (OptimizeLogic.Approved(before) == StartupState.Off) throw new ChangeRefusedException($"{name} is already off.");
        var target = store.Target(place, name);
        if (target.App == null) throw new ChangeRefusedException($"{OptimizeLogic.FriendlyName(name)} isn't an app this version can verify. Use Task Manager, Startup apps, instead.");
        return new(place, name, target, before, $"{OptimizeLogic.FriendlyName(name)} will no longer start when you sign in. The app itself stays installed, and this can be undone.\n\nVerified app: {target.App}\nStarts: {target.Command}");
    }

    public ChangeResult Apply(ChangePreview preview) => Locked(() =>
    {
        var records = Reconcile(log.Load());
        var now = Preview(preview.Place, preview.Name);
        if (now.Target != preview.Target) throw new ChangeRefusedException("This entry now starts something else. Nothing was changed.");
        if (!Same(now.Before, preview.Before)) throw new ChangeRefusedException("This entry changed after the preview. Preview it again.");
        ChangeLog.MakeRoom(records);
        byte[] after = [3, 0, 0, 0, .. BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc())];
        var record = new ChangeRecord(Guid.NewGuid(), DateTime.UtcNow, preview.Place, preview.Name, preview.Target, preview.Before, after, ChangeStatus.Pending);
        records.Add(record);
        log.Save(records);
        return Finish(records, record, after, ChangeStatus.Applied, "Turned off.");
    });

    public ChangeResult Undo(Guid id) => Locked(() =>
    {
        var records = Reconcile(log.Load());
        var record = records.Find(r => r.Id == id) ?? throw new ChangeRefusedException("That change isn't in the log.");
        if (record.Status != ChangeStatus.Applied) throw new ChangeRefusedException("That change has nothing to undo.");
        if (!store.Exists(record.Place, record.Name)) throw new ChangeRefusedException("That startup entry no longer exists.");
        if (!Same(store.Read(record.Place, record.Name), record.After)) throw new ChangeRefusedException("This entry was changed by something else, so undo left it alone.");
        if (store.Target(record.Place, record.Name) != record.Target) throw new ChangeRefusedException("This entry now starts something else, or the app can't be verified. Undo left it alone. Use Task Manager, Startup apps.");
        record = Replace(records, record with { Status = ChangeStatus.UndoPending });
        log.Save(records);
        return Finish(records, record, record.Before, ChangeStatus.Undone, "Restored.");
    });

    // Run when the app starts: settles anything a crash or power loss interrupted. Never writes to Windows.
    public ChangeHistory Recover()
    {
        List<ChangeRecord> records = [];
        var result = Locked(() => { records = Reconcile(log.Load()); return new(true, ""); });
        return new(records, result.Ok ? null : result.Message);
    }

    // Undo needs both: Windows still holds what this app wrote, and the entry still starts the same verified app.
    public bool CanUndo(ChangeRecord record) => StillOff(record) && store.Target(record.Place, record.Name) == record.Target;

    public bool StillOff(ChangeRecord record) => record.Status == ChangeStatus.Applied
        && store.Exists(record.Place, record.Name) && Same(store.Read(record.Place, record.Name), record.After);

    private ChangeResult Finish(List<ChangeRecord> records, ChangeRecord record, byte[]? value, ChangeStatus done, string message)
    {
        string? error = null;
        var previous = store.Read(record.Place, record.Name);
        try { store.Write(record.Place, record.Name, value); }
        catch (Exception e) { error = e.GetType().Name; }
        // Windows can't check and write in one step. If the entry was swapped in between, put its setting back.
        bool swapped = !store.Exists(record.Place, record.Name) || store.Target(record.Place, record.Name) != record.Target;
        if (swapped && Same(store.Read(record.Place, record.Name), value))
            try { store.Write(record.Place, record.Name, previous); }
            catch (Exception e) { error = e.GetType().Name; }
        // Trust what Windows now holds, not whether the write returned.
        record = Replace(records, Settle(record));
        log.Save(records);
        if (swapped) return new(false, record.Status == done ? "This entry was swapped during the change and couldn't be put back. Check it in Task Manager, Startup apps." : "This entry was swapped during the change, so its setting was put back.", record);
        return record.Status == done ? new(true, message, record) : new(false, $"The change didn't take effect{(error == null ? "" : $" ({error})")}.", record);
    }

    private List<ChangeRecord> Reconcile(List<ChangeRecord> records)
    {
        bool changed = false;
        foreach (var record in records.Where(r => r.Status is ChangeStatus.Pending or ChangeStatus.UndoPending).ToArray())
        {
            Replace(records, Settle(record));
            changed = true;
        }
        if (changed) log.Save(records);
        return records;
    }

    private ChangeRecord Settle(ChangeRecord record)
    {
        var current = store.Read(record.Place, record.Name);
        return record with
        {
            Status = Same(current, record.After) ? ChangeStatus.Applied
                : !Same(current, record.Before) ? ChangeStatus.Conflict
                : record.Status == ChangeStatus.Pending ? ChangeStatus.NotApplied : ChangeStatus.Undone
        };
    }

    private static ChangeRecord Replace(List<ChangeRecord> records, ChangeRecord record) => records[records.FindIndex(r => r.Id == record.Id)] = record;
    private static bool Same(byte[]? a, byte[]? b) => a is null || b is null ? a is null && b is null : a.AsSpan().SequenceEqual(b);

    // One name per Windows account, shared by all of its sessions.
    internal static string LockName => $@"Global\PerformanceStudio.Changes.{WindowsIdentity.GetCurrent().User}";

    private static ChangeResult Locked(Func<ChangeResult> action)
    {
        using var mutex = new Mutex(false, LockName);
        bool held = false;
        try
        {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(3)); }
            catch (AbandonedMutexException) { held = true; }
            if (!held) return new(false, "Another Performance Studio window is making a change. Try again.");
            return action();
        }
        catch (ChangeRefusedException e) { return new(false, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(false, $"Couldn't finish: {e.GetType().Name}. The next check will settle it."); }
        finally { if (held) mutex.ReleaseMutex(); }
    }
}

// Current user only. Writes a single value under StartupApproved and never touches the startup entry itself.
internal sealed class RegistryStartupStore : IStartupStore
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public bool Exists(StartupPlace place, string name)
    {
        if (place == StartupPlace.UserFolder)
            return Path.GetFileName(name) == name && !name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), name));
        using var run = Registry.CurrentUser.OpenSubKey(Run);
        return run?.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase) == true;
    }

    // Reads the entry fresh every time. Anything unreadable or unusual gets no App, so it can't be changed.
    public StartupTarget Target(StartupPlace place, string name)
    {
        string command = "";
        try
        {
            string? program;
            if (place == StartupPlace.UserRun)
            {
                using var run = Registry.CurrentUser.OpenSubKey(Run);
                if (run?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string text) return new("", null);
                command = text;
                program = run.GetValueKind(name) == RegistryValueKind.String ? ApprovedApps.Program(text) : null;
            }
            else
            {
                if (!name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(name) != name) return new("", null);
                var link = Shortcut.Read(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), name));
                command = $"\"{link.Path}\" {link.Arguments}".TrimEnd() + (link.Folder == "" ? "" : $" (in {link.Folder})");
                program = link.Arguments == "" && ApprovedApps.LocalExe(link.Path) ? link.Path : null;
            }
            return new(command, ApprovedApps.Match(program, Signature.Publisher));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or COMException or ArgumentException or NotSupportedException or System.Security.Cryptography.CryptographicException) { return new(command, null); }
    }

    public byte[]? Read(StartupPlace place, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath(place));
        if (key?.GetValue(name) is not { } value) return null;
        return value as byte[] ?? throw new ChangeRefusedException($"Windows stores {name} in a form this app doesn't recognize.");
    }

    public void Write(StartupPlace place, string name, byte[]? value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath(place), true);
        if (value == null) key.DeleteValue(name, false);
        else key.SetValue(name, value, RegistryValueKind.Binary);
    }

    private static string KeyPath(StartupPlace place) => Approved + (place == StartupPlace.UserRun ? "Run" : "StartupFolder");
}
