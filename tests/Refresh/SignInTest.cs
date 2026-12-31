using Microsoft.Win32;
namespace PerformanceStudio;

// Manual check on a real PC: does Windows skip an entry that this app turned off?
// Touches only its own two entries and folder. Steps: --signin setup, sign out and in, --signin check, --signin cleanup.
static class SignInTest
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string On = "PerformanceStudioTestOn", Off = "PerformanceStudioTestOff";
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PerformanceStudio", "signin-test");
    static string Marker(string name) => Path.Combine(Folder, name + ".txt");
    static StartupChanges Changes() => new(new Trusting(new RegistryStartupStore()), new ChangeLog(Path.Combine(Folder, "changes.json")));

    public static void Run(string step)
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? throw new Exception("Run key is missing.");
        if (step == "setup")
        {
            if (Directory.Exists(Folder) || run.GetValue(On) != null || run.GetValue(Off) != null) throw new Exception("A sign-in test is already set up.");
            Directory.CreateDirectory(Folder);
            string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            foreach (var name in new[] { On, Off }) run.SetValue(name, $"\"{cmd}\" /d /c echo ran>\"{Marker(name)}\"");
            var changes = Changes();
            var result = changes.Apply(changes.Preview(StartupPlace.UserRun, Off));
            Console.WriteLine($"turned off: {result.Ok} {result.Message}");
        }
        else if (step == "check")
        {
            bool on = File.Exists(Marker(On)), off = File.Exists(Marker(Off));
            Console.WriteLine($"entry left on ran: {on}; entry turned off ran: {off}; result: {(!on ? "INCONCLUSIVE" : off ? "FAIL" : "PASS")}");
        }
        else if (step == "cleanup")
        {
            var changes = Changes();
            foreach (var record in changes.Recover().Records.Where(r => r.Status == ChangeStatus.Applied)) Console.WriteLine($"undo: {changes.Undo(record.Id).Message}");
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
            foreach (var name in new[] { On, Off }) { run.DeleteValue(name, false); approved?.DeleteValue(name, false); }
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        }
        else throw new Exception("Use setup, check or cleanup.");
        foreach (var e in OptimizeReader.Startup().Where(e => e.Name is On or Off)) Console.WriteLine($"{e.Name}: {e.State}");
    }
}
