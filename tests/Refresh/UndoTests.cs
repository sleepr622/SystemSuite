using System.Diagnostics;
using Microsoft.Win32;
namespace PerformanceStudio;

// The default checks use an in-memory store. The live checks write to the registry and only run inside Windows Sandbox.
static class UndoTests
{
    static StartupTarget Safe(string name) => new($@"C:\Apps\{name}.exe", "Test app");
    sealed class Memory : IStartupStore
    {
        public readonly Dictionary<string, byte[]?> Entries = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, StartupTarget> Targets = new(StringComparer.OrdinalIgnoreCase);
        public StartupTarget? SwapOnWrite;
        public int Writes;
        public string Mode = "";
        public bool Exists(StartupPlace place, string name) => Entries.ContainsKey(name);
        public byte[]? Read(StartupPlace place, string name) => Entries.GetValueOrDefault(name);
        public StartupTarget Target(StartupPlace place, string name) => Targets.GetValueOrDefault(name) ?? Safe(name);
        public Action? Race;
        public bool Write(StartupPlace place, string name, byte[]? expected, byte[]? value, Func<bool> confirm)
        {
            Race?.Invoke(); Race = null;
            var now = Entries.GetValueOrDefault(name);
            if (now is null != expected is null || !now.AsSpan().SequenceEqual(expected) || !confirm()) return false;
            Writes++;
            if (Mode == "fail") throw new UnauthorizedAccessException();
            if (Mode == "ignore") return true;
            Entries[name] = value;
            if (SwapOnWrite is { } swap) { Targets[name] = swap; SwapOnWrite = null; if (Mode == "stuck") Mode = "fail"; }
            if (Mode == "late") throw new IOException();
            return true;
        }
    }
    sealed class Dying(IStartupStore inner, bool before) : IStartupStore
    {
        public bool Exists(StartupPlace place, string name) => inner.Exists(place, name);
        public byte[]? Read(StartupPlace place, string name) => inner.Read(place, name);
        public StartupTarget Target(StartupPlace place, string name) => inner.Target(place, name);
        public bool Write(StartupPlace place, string name, byte[]? expected, byte[]? value, Func<bool> confirm)
        {
            if (!before) inner.Write(place, name, expected, value, confirm);
            Process.GetCurrentProcess().Kill();
            Thread.Sleep(Timeout.Infinite);
            return false;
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
            var mine = new StartupEntry("Game", "This user", StartupState.On, run, "Game", "Test app");
            Check(OptimizeLogic.CanTurnOff(mine) && !new[] { mine with { Place = null }, mine with { App = null }, mine with { State = StartupState.Off }, mine with { State = StartupState.Unknown }, mine with { Key = "GoogleUpdater1" }, mine with { Name = "RtkAudUService" } }.Any(OptimizeLogic.CanTurnOff), "turn off is offered only for this user's own verified entries");
            var stale = changes.Preview(run, "Chat"); store.Entries["Chat"] = [6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]; int writes = store.Writes;
            Check(!changes.Apply(stale).Ok && store.Writes == writes, "refuse a stale preview");
            store.Entries["Chat"] = on; chat = changes.Apply(changes.Preview(run, "Chat")).Record!; store.Entries["Chat"] = on; writes = store.Writes;
            Check(!changes.Undo(chat.Id).Ok && store.Writes == writes, "undo leaves later changes alone");

            var other1 = new StartupTarget(@"C:\Apps\Other.exe", "Test app");
            store.Entries["Game"] = null; preview = changes.Preview(run, "Game"); store.Targets["Game"] = other1; writes = store.Writes;
            Check(!changes.Apply(preview).Ok && store.Writes == writes, "refuse when the entry starts something else after the preview");
            store.Targets["Game"] = Safe("Game") with { App = null };
            Check(!changes.Apply(preview).Ok && Refused(() => changes.Preview(run, "Game")) && store.Writes == writes, "refuse an app that can't be verified");
            store.Targets.Clear(); store.SwapOnWrite = other1; var swapped = changes.Apply(changes.Preview(run, "Game"));
            Check(!swapped.Ok && store.Entries["Game"] == null && log.Load()[^1].Status == ChangeStatus.NotApplied, "a swap during turn off is put back");
            store.Targets.Clear(); store.SwapOnWrite = other1; store.Mode = "stuck"; swapped = changes.Apply(changes.Preview(run, "Game")); store.Mode = "";
            Check(!swapped.Ok && swapped.Message.Contains("couldn't be put back") && log.Load()[^1].Status == ChangeStatus.Applied, "a swap that can't be put back is reported");
            store.Targets.Clear(); var tied = log.Load()[^1]; store.Targets["Game"] = other1; writes = store.Writes;
            Check(changes.StillOff(tied) && !changes.CanUndo(tied) && !changes.Undo(tied.Id).Ok && store.Writes == writes, "undo refuses a different app under the same name");
            store.Targets.Clear(); store.SwapOnWrite = other1; swapped = changes.Undo(tied.Id);
            Check(!swapped.Ok && store.Entries["Game"]!.SequenceEqual(tied.After) && log.Load().Single(r => r.Id == tied.Id).Status == ChangeStatus.Applied, "a swap during undo is put back");
            store.Targets.Clear(); Check(changes.CanUndo(tied) && changes.Undo(tied.Id).Ok, "undo works once the same app is back");

            byte[] theirs = [2, 0, 0, 0, 9, 9, 9, 9, 9, 9, 9, 9];
            store.Entries["Game"] = null; preview = changes.Preview(run, "Game"); writes = store.Writes; store.Race = () => store.Entries["Game"] = theirs;
            var raced = changes.Apply(preview);
            Check(!raced.Ok && store.Writes == writes && store.Entries["Game"] == theirs && log.Load()[^1].Status == ChangeStatus.NotApplied, "an outside change at the last moment is kept when turning off");
            store.Entries["Game"] = null; var kept = changes.Apply(changes.Preview(run, "Game")).Record!; writes = store.Writes; store.Race = () => store.Entries["Game"] = theirs;
            Check(!changes.Undo(kept.Id).Ok && store.Writes == writes && store.Entries["Game"] == theirs && !changes.CanUndo(kept), "an outside change at the last moment is kept when undoing");
            store.Entries["Game"] = null; preview = changes.Preview(run, "Game"); writes = store.Writes; store.Race = () => store.Targets["Game"] = other1;
            Check(!changes.Apply(preview).Ok && store.Writes == writes, "an app swapped at the last moment is left alone"); store.Targets.Clear();
            var lost = tied with { Id = Guid.NewGuid(), Status = ChangeStatus.Conflict, TimeUtc = DateTime.UtcNow };
            Check(StartupChanges.Unsettled([tied, lost], DateTime.UtcNow).SequenceEqual([lost]) && StartupChanges.Unsettled([lost, tied], DateTime.UtcNow).Length == 0 && StartupChanges.Unsettled([lost], DateTime.UtcNow.AddDays(8)).Length == 0, "an unsettled entry is reported until it changes again or a week passes");

            string gemini = @"C:\Apps\GeminiAppLauncher.exe";
            Check(ApprovedApps.Match(gemini, _ => "Google LLC") == "Gemini" && new[] { ApprovedApps.Match(gemini, _ => null), ApprovedApps.Match(gemini, _ => "Ollama Inc."), ApprovedApps.Match(@"C:\Apps\Gemini.exe", _ => "Google LLC"), ApprovedApps.Match(null, _ => "Google LLC") }.All(a => a == null), "approve only the right program from the right publisher");
            Check(ApprovedApps.Program($"\"{gemini}\"") == gemini && ApprovedApps.Program(gemini) == gemini && ApprovedApps.Program(@"""C:\My Apps\ollama app.exe""") != null, "read plain startup commands");
            Check(new[] { $"\"{gemini}\" --x", gemini + " --x", @"C:\My Apps\ollama app.exe", "GeminiAppLauncher.exe", @"\\server\x\GeminiAppLauncher.exe", @"C:\Apps\..\GeminiAppLauncher.exe", @"%APPDATA%\GeminiAppLauncher.exe", @"C:\Apps\a.exe:GeminiAppLauncher.exe", @"C:\Apps\GeminiAppLauncher.cmd", "" }.All(c => ApprovedApps.Program(c) == null), "refuse ambiguous startup commands");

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
                var one = new ChangeRecord(Guid.NewGuid(), DateTime.UtcNow, run, "Game", Safe("Game"), null, store.Entries["Off"]!, status);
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
            foreach (var bad in new[] { "", "{", "null", good.Replace("\"Version\": 2", "\"Version\": 1"), good.Replace("\"App\": \"Test app\"", "\"App\": null"), good.Replace("\"Target\":", "\"Other\":"), good.Replace("\"UserRun\"", "\"AllUsers\""), good.Replace("\"UserRun\"", "0"), good.Replace("\"Name\": \"Game\"", "\"Name\": null"), good.Replace("\"Name\": \"Game\"", "\"Extra\": 1, \"Name\": \"Game\""), new string(' ', ChangeLog.MaxBytes + 1) })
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
            var other = new Thread(() => { using var m = new Mutex(false, StartupChanges.LockName); m.WaitOne(); taken.Set(); release.Wait(); m.ReleaseMutex(); });
            other.Start(); taken.Wait();
            try { Check(changes.Apply(preview).Message.Contains("Another"), "one change at a time across windows"); } finally { release.Set(); other.Join(); }
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void Live(string[] args)
    {
        if (Environment.UserName != "WDAGUtilityAccount") throw new Exception("Live checks only run inside Windows Sandbox.");
        const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run", approvedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        IStartupStore store = new Trusting(new RegistryStartupStore()); string path = ChangeLog.DefaultPath;
        if (args is ["--live", "die", var moment]) { var dying = new StartupChanges(new Dying(store, moment == "before"), new(path)); dying.Apply(dying.Preview(StartupPlace.UserRun, "UndoTest")); return; }
        var changes = new StartupChanges(store, new(path));
        using var run = Registry.CurrentUser.CreateSubKey(runKey, true);
        run.SetValue("UndoTest", @"C:\Windows\System32\where.exe");
        StartupState Shown() => OptimizeReader.Startup().Single(e => e.Name == "UndoTest").State;
        string Snapshot() { using var k = Registry.CurrentUser.OpenSubKey(approvedKey); return string.Join("|", (k?.GetValueNames() ?? []).Order().Select(n => n + Convert.ToHexString((byte[])k!.GetValue(n)!))) + run.GetValue("UndoTest"); }
        foreach (byte[]? start in new byte[]?[] { null, [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] })
        {
            Seed("UndoTest", start); string original = Snapshot();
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
        Contest();
        Real();
    }

    static void Seed(string name, byte[]? value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true);
        if (value == null) key.DeleteValue(name, false); else key.SetValue(name, value, RegistryValueKind.Binary);
    }

    // Another writer fights over the same entry in the real registry. Our write must never replace a value we didn't expect.
    static void Contest()
    {
        const string name = "Contest"; const StartupPlace run = StartupPlace.UserRun; var store = new RegistryStartupStore();
        byte[] Value(byte kind, int n) => [kind, 0, 0, 0, .. BitConverter.GetBytes(n), 0, 0, 0, 0];
        Seed(name, Value(2, 1));
        Check(!store.Write(run, name, Value(2, 1), Value(3, 1), () => { Seed(name, Value(2, 2)); return true; }) && store.Read(run, name)!.SequenceEqual(Value(2, 2)), "LIVE a change between the check and the commit is kept");
        Check(!store.Write(run, name, Value(2, 2), Value(3, 2), () => { Seed(name, null); return true; }) && store.Read(run, name) == null, "LIVE a removal between the check and the commit is kept");
        Check(!store.Write(run, name, Value(2, 2), Value(3, 2), () => true) && store.Read(run, name) == null, "LIVE an unexpected value is left alone");
        Check(!store.Write(run, name, null, Value(3, 2), () => false) && store.Read(run, name) == null, "LIVE nothing is written when the app check fails");
        Check(store.Write(run, name, null, Value(3, 2), () => true) && store.Write(run, name, Value(3, 2), null, () => true) && store.Read(run, name) == null, "LIVE an uncontested change goes through");
        int written = 0, refused = 0, lost = 0, seen = 0; using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8)); Seed(name, Value(2, 0));
        var other = new Thread(() =>
        {
            for (int n = 1; !stop.IsCancellationRequested; n++)
            {
                Seed(name, Value(2, n)); if (n % 3 == 0) Thread.Sleep(1);
                var now = store.Read(run, name)!; if (now[0] == 3) { seen++; if (BitConverter.ToInt32(now, 4) != n) lost++; }
            }
        });
        other.Start();
        while (!stop.IsCancellationRequested)
        {
            var now = store.Read(run, name)!; if (now[0] == 3) continue;
            if (store.Write(run, name, now, Value(3, BitConverter.ToInt32(now, 4)), () => true)) written++; else refused++;
        }
        other.Join(); Seed(name, null);
        Console.WriteLine($"contest: {written} written, {refused} refused, {seen} seen by the other writer, {lost} lost");
        Check(written > 20 && refused > 20 && seen > 20 && lost == 0, "LIVE no outside change was lost under contention");
    }

    // Real signed programs, mapped into the Sandbox. Checks the actual signature and shortcut code, with no stand-in.
    static void Real()
    {
        const string app = "GeminiAppLauncher.exe"; string folder = Directory.CreateDirectory(@"C:\real").FullName, good = Path.Combine(folder, app), link = "Real.lnk";
        var store = new RegistryStartupStore(); var changes = new StartupChanges(store, new(Path.Combine(folder, "changes.json")));
        using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        string? App(object value, RegistryValueKind kind = RegistryValueKind.String) { run.SetValue("Real", value, kind); return store.Target(StartupPlace.UserRun, "Real").App; }
        File.Copy(Path.Combine(@"C:\signed", app), good, true);
        Console.WriteLine($"signer {Signature.Publisher(good) ?? "none"}");
        Check(App($"\"{good}\"") == "Gemini", "LIVE a really signed approved app is accepted");
        Check(App($"\"{good}\" --x") == null && App($"\"{good}\"", RegistryValueKind.ExpandString) == null && App(@"C:\Windows\System32\where.exe") == null && App(Path.Combine(folder, "missing", app)) == null, "LIVE arguments, expandable text, unknown and missing programs are refused");
        string fake = Directory.CreateDirectory(Path.Combine(folder, "fake")).FullName; File.Copy(@"C:\Windows\System32\where.exe", Path.Combine(fake, app), true);
        string edited = Directory.CreateDirectory(Path.Combine(folder, "edited")).FullName; var bytes = File.ReadAllBytes(good); bytes[bytes.Length / 2] ^= 1; File.WriteAllBytes(Path.Combine(edited, app), bytes);
        string other = Directory.CreateDirectory(Path.Combine(folder, "other")).FullName; File.Copy(@"C:\signed\ollama app.exe", Path.Combine(other, app), true);
        Check(new[] { fake, edited, other }.All(f => App(Path.Combine(f, app)) == null), "LIVE unsigned, edited and wrong-publisher copies are refused");
        App($"\"{good}\""); var preview = changes.Preview(StartupPlace.UserRun, "Real"); App(Path.Combine(fake, app));
        Check(!changes.Apply(preview).Ok && store.Read(StartupPlace.UserRun, "Real") == null, "LIVE a swap after confirmation is refused");
        App($"\"{good}\""); var done = changes.Apply(changes.Preview(StartupPlace.UserRun, "Real")).Record!; File.Copy(Path.Combine(fake, app), good, true);
        Check(!changes.CanUndo(done) && !changes.Undo(done.Id).Ok, "LIVE undo refuses a replaced program at the same path");
        File.Copy(Path.Combine(@"C:\signed", app), good, true); Check(changes.Undo(done.Id).Ok && store.Read(StartupPlace.UserRun, "Real") == null, "LIVE undo works for the original program");

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), link);
        void Link(string target, string arguments) { var s = shell.CreateShortcut(file); s.TargetPath = target; s.Arguments = arguments; s.Save(); }
        string ollama = Path.Combine(folder, "ollama app.exe"); File.Copy(@"C:\signed\ollama app.exe", ollama, true);
        Link(ollama, ""); Check(store.Target(StartupPlace.UserFolder, link).App == "Ollama", "LIVE a shortcut to an approved app is accepted");
        done = changes.Apply(changes.Preview(StartupPlace.UserFolder, link)).Record!; Link(ollama, "--x");
        Check(!changes.CanUndo(done) && !changes.Undo(done.Id).Ok, "LIVE undo refuses a shortcut with new arguments");
        Link(@"C:\Windows\System32\where.exe", ""); Check(!changes.Undo(done.Id).Ok, "LIVE undo refuses a shortcut to another program");
        Link(ollama, ""); Check(changes.Undo(done.Id).Ok, "LIVE undo works for the original shortcut");
        run.DeleteValue("Real"); File.Delete(file);
    }
}

// Test only: treats every entry as verified, so harmless stand-in programs can be used.
sealed class Trusting(IStartupStore inner) : IStartupStore
{
    public bool Exists(StartupPlace place, string name) => inner.Exists(place, name);
    public StartupTarget Target(StartupPlace place, string name) => inner.Target(place, name) with { App = "Test app", Command = inner.Target(place, name).Command is { Length: > 0 } c ? c : name };
    public byte[]? Read(StartupPlace place, string name) => inner.Read(place, name);
    public bool Write(StartupPlace place, string name, byte[]? expected, byte[]? value, Func<bool> confirm) => inner.Write(place, name, expected, value, confirm);
}
