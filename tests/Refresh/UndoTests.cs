using System.Diagnostics;
using Microsoft.Win32;
namespace PerformanceStudio;

// The default checks use an in-memory store. The live checks write to the registry and only run inside Windows Sandbox.
static class UndoTests
{
    sealed class Memory : IStartupStore
    {
        public readonly Dictionary<string, byte[]?> Entries = new(StringComparer.OrdinalIgnoreCase);
        public int Writes;
        public string Mode = "";
        public bool Exists(StartupPlace place, string name) => Entries.ContainsKey(name);
        public byte[]? Read(StartupPlace place, string name) => Entries.GetValueOrDefault(name);
        public void Write(StartupPlace place, string name, byte[]? value)
        {
            Writes++;
            if (Mode == "fail") throw new UnauthorizedAccessException();
            if (Mode == "ignore") return;
            Entries[name] = value;
            if (Mode == "late") throw new IOException();
        }
    }
    sealed class Dying(IStartupStore inner, bool before) : IStartupStore
    {
        public bool Exists(StartupPlace place, string name) => inner.Exists(place, name);
        public byte[]? Read(StartupPlace place, string name) => inner.Read(place, name);
        public void Write(StartupPlace place, string name, byte[]? value)
        {
            if (!before) inner.Write(place, name, value);
            Process.GetCurrentProcess().Kill();
            Thread.Sleep(Timeout.Infinite);
        }
    }
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static bool Refused(Action action) { try { action(); return false; } catch (ChangeRefusedException) { return true; } }

    public static void Run()
    {
        string folder = Directory.CreateTempSubdirectory("PerformanceStudio-tests-").FullName, path = Path.Combine(folder, "changes.json");
        try
        {
            byte[] on = [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            const StartupPlace run = StartupPlace.UserRun;
            var store = new Memory(); store.Entries["Game"] = null; store.Entries["Chat"] = on; store.Entries["OddApp"] = [2]; store.Entries["Off"] = [3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]; store.Entries["GoogleUpdater1"] = null;
            var log = new ChangeLog(path); var changes = new StartupChanges(store, log);
            var preview = changes.Preview(run, "Game");
            Check(store.Writes == 0 && !File.Exists(path) && preview.Summary.Contains("can be undone"), "preview changes nothing");
            Check(new[] { "GoogleUpdater1", "Missing", "OddApp", "Off", "", "bad\nname" }.All(n => Refused(() => changes.Preview(run, n))), "refuse protected, missing, unknown and invalid entries");
            var applied = changes.Apply(preview);
            Check(applied.Ok && OptimizeLogic.Approved(store.Entries["Game"]) == StartupState.Off && log.Load().Single().Status == ChangeStatus.Applied, "apply is verified and logged");
            Check(changes.Undo(applied.Record!.Id).Ok && store.Entries["Game"] == null && log.Load().Single().Status == ChangeStatus.Undone, "undo restores a missing record");
            Check(!changes.Undo(applied.Record.Id).Ok && !changes.Undo(Guid.NewGuid()).Ok, "refuse repeated or unknown undo");
            var chat = changes.Apply(changes.Preview(run, "Chat")).Record!;
            Check(changes.Undo(chat.Id).Ok && store.Entries["Chat"]!.SequenceEqual(on), "undo restores exact bytes");

            var ours = changes.Apply(changes.Preview(run, "Chat")).Record!; bool offered = changes.CanUndo(ours); store.Entries["Chat"] = on;
            Check(offered && !changes.CanUndo(ours) && !changes.CanUndo(chat), "undo is offered only while our change is in place");
            var mine = new StartupEntry("Game", "This user", StartupState.On, run, "Game");
            Check(OptimizeLogic.CanTurnOff(mine) && !new[] { mine with { Place = null }, mine with { State = StartupState.Off }, mine with { State = StartupState.Unknown }, mine with { Key = "GoogleUpdater1" }, mine with { Name = "RtkAudUService" } }.Any(OptimizeLogic.CanTurnOff), "turn off is offered only for this user's own entries");
            var stale = changes.Preview(run, "Chat"); store.Entries["Chat"] = [6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]; int writes = store.Writes;
            Check(!changes.Apply(stale).Ok && store.Writes == writes, "refuse a stale preview");
            store.Entries["Chat"] = on; chat = changes.Apply(changes.Preview(run, "Chat")).Record!; store.Entries["Chat"] = on; writes = store.Writes;
            Check(!changes.Undo(chat.Id).Ok && store.Writes == writes, "undo leaves later changes alone");

            foreach (var (mode, status) in new[] { ("fail", ChangeStatus.NotApplied), ("ignore", ChangeStatus.NotApplied), ("late", ChangeStatus.Applied) })
            {
                store.Entries["Game"] = null; store.Mode = mode;
                var result = changes.Apply(changes.Preview(run, "Game")); store.Mode = "";
                Check(result.Ok == (status == ChangeStatus.Applied) && log.Load()[^1].Status == status, $"write problem '{mode}' is reported truthfully");
            }
            Check(changes.Undo(log.Load()[^1].Id).Ok, "undo after a late write error");

            var records = log.Load(); records.RemoveAll(r => r.Name == "Game");
            ChangeRecord Interrupted(byte[]? now, ChangeStatus status)
            {
                store.Entries["Game"] = now;
                var one = new ChangeRecord(Guid.NewGuid(), DateTime.UtcNow, run, "Game", null, store.Entries["Off"]!, status);
                log.Save([.. records, one]); writes = store.Writes;
                var settled = changes.Recover().Records.Single(r => r.Id == one.Id);
                Check(store.Writes == writes && log.Load().Single(r => r.Id == one.Id).Status == settled.Status, "recovery saves its finding without changing Windows");
                return settled;
            }
            var off = store.Entries["Off"];
            Check(Interrupted(null, ChangeStatus.Pending).Status == ChangeStatus.NotApplied, "interrupted before the change");
            var half = Interrupted(off, ChangeStatus.Pending);
            Check(half.Status == ChangeStatus.Applied && changes.Undo(half.Id).Ok, "interrupted after the change can be undone");
            Check(Interrupted(null, ChangeStatus.UndoPending).Status == ChangeStatus.Undone && Interrupted(off, ChangeStatus.UndoPending).Status == ChangeStatus.Applied, "interrupted undo");
            Check(Interrupted(on, ChangeStatus.Pending).Status == ChangeStatus.Conflict, "unexpected state is a conflict");

            string good = File.ReadAllText(path); store.Entries["Game"] = null; preview = changes.Preview(run, "Game");
            foreach (var bad in new[] { "", "{", "null", good.Replace("\"Version\": 1", "\"Version\": 2"), good.Replace("\"UserRun\"", "\"AllUsers\""), good.Replace("\"UserRun\"", "0"), good.Replace("\"Name\": \"Game\"", "\"Name\": null"), good.Replace("\"Name\": \"Game\"", "\"Extra\": 1, \"Name\": \"Game\""), new string(' ', ChangeLog.MaxBytes + 1) })
            {
                if (bad == good) throw new Exception("tamper case did not change the log");
                File.WriteAllText(path, bad); writes = store.Writes;
                if (changes.Recover().Error == null) throw new Exception("damaged log not reported");
                if (changes.Apply(preview).Ok || store.Writes != writes || File.ReadAllText(path) != bad) throw new Exception("damaged log accepted");
            }
            Check(true, "damaged logs block changes and are left untouched");
            File.WriteAllText(path, good);

            var full = Enumerable.Range(0, ChangeLog.MaxRecords).Select(i => half with { Id = Guid.NewGuid(), Status = ChangeStatus.Applied }).ToList();
            Check(Refused(() => ChangeLog.MakeRoom(full)) && full.Count == ChangeLog.MaxRecords, "full log keeps changes that can be undone");
            full[7] = full[7] with { Status = ChangeStatus.Undone }; ChangeLog.MakeRoom(full);
            Check(full.Count == ChangeLog.MaxRecords - 1 && full.All(r => r.Status == ChangeStatus.Applied), "full log drops finished entries first");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { writes = store.Writes; Check(!changes.Apply(preview).Ok && store.Writes == writes, "no change when the log can't be used"); }
            using var taken = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            var other = new Thread(() => { using var m = new Mutex(false, @"Local\PerformanceStudio.Changes"); m.WaitOne(); taken.Set(); release.Wait(); m.ReleaseMutex(); });
            other.Start(); taken.Wait();
            try { Check(changes.Apply(preview).Message.Contains("Another"), "one change at a time across windows"); } finally { release.Set(); other.Join(); }
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void Live(string[] args)
    {
        if (Environment.UserName != "WDAGUtilityAccount") throw new Exception("Live checks only run inside Windows Sandbox.");
        const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run", approvedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        var store = new RegistryStartupStore(); string path = ChangeLog.DefaultPath;
        if (args is ["--live", "die", var moment]) { var dying = new StartupChanges(new Dying(store, moment == "before"), new(path)); dying.Apply(dying.Preview(StartupPlace.UserRun, "UndoTest")); return; }
        var changes = new StartupChanges(store, new(path));
        using var run = Registry.CurrentUser.CreateSubKey(runKey, true);
        run.SetValue("UndoTest", @"C:\Windows\System32\where.exe");
        StartupState Shown() => OptimizeReader.Startup().Single(e => e.Name == "UndoTest").State;
        string Snapshot() { using var k = Registry.CurrentUser.OpenSubKey(approvedKey); return string.Join("|", (k?.GetValueNames() ?? []).Order().Select(n => n + Convert.ToHexString((byte[])k!.GetValue(n)!))) + run.GetValue("UndoTest"); }
        foreach (byte[]? start in new byte[]?[] { null, [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] })
        {
            store.Write(StartupPlace.UserRun, "UndoTest", start); string original = Snapshot();
            var done = changes.Apply(changes.Preview(StartupPlace.UserRun, "UndoTest"));
            Check(done.Ok && Shown() == StartupState.Off && run.GetValue("UndoTest") != null, "LIVE turned off, entry kept");
            Check(new StartupChanges(store, new(path)).Undo(done.Record!.Id).Ok && Shown() == StartupState.On && Snapshot() == original, "LIVE undo restores the registry exactly");
            foreach (var when in new[] { "before", "after" })
            {
                using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--live die {when}") { UseShellExecute = false })!;
                Check(child.WaitForExit(20000) && child.ExitCode != 0, $"LIVE process killed {when} the write");
                var last = changes.Recover().Records[^1];
                if (when == "before") Check(last.Status == ChangeStatus.NotApplied && Snapshot() == original, "LIVE nothing changed");
                else Check(last.Status == ChangeStatus.Applied && changes.Undo(last.Id).Ok && Snapshot() == original, "LIVE found after the kill and undone");
            }
        }
        string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "UndoTest2.lnk"); File.WriteAllText(link, "x");
        var file = changes.Apply(changes.Preview(StartupPlace.UserFolder, "UndoTest2.lnk"));
        Check(file.Ok && OptimizeReader.Startup().Single(e => e.Name == "UndoTest2").State == StartupState.Off && changes.Undo(file.Record!.Id).Ok && OptimizeReader.Startup().Single(e => e.Name == "UndoTest2").State == StartupState.On && File.Exists(link), "LIVE startup folder item off and restored");
        Check(Refused(() => changes.Preview(StartupPlace.UserFolder, @"..\UndoTest2.lnk")), "LIVE reject path in name");
    }
}
