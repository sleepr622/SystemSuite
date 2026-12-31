using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PerformanceStudio;

// Reads only. Registry keys are opened without write access and nothing is stored or sent.
internal static class OptimizeReader
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    private const string StoreTasks = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    public static MemoryTotals Totals()
    {
        var p = new PerformanceInformation { Size = (uint)Marshal.SizeOf<PerformanceInformation>() };
        if (!GetPerformanceInfo(ref p, p.Size)) throw new Win32Exception(Marshal.GetLastWin32Error());
        long Bytes(nuint pages) => checked((long)((ulong)pages * p.PageSize));
        return new MemoryTotals(Bytes(p.PhysicalTotal - p.PhysicalAvailable), Bytes(p.PhysicalTotal), Bytes(p.SystemCache), Bytes(p.CommitTotal), Bytes(p.CommitLimit));
    }

    public static AppMemory[] Apps(int take)
    {
        var rows = new List<(string, long, long?)>();
        var ram = Ram();
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                try { if (process.Id != 0) rows.Add((process.ProcessName, process.PrivateMemorySize64, ram.TryGetValue(process.Id, out long now) ? now : null)); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            }
        return OptimizeLogic.Group(rows, take);
    }

    // Private working set by process ID. Instances are named "app:1234". Empty if the counter isn't available.
    private static Dictionary<int, long> Ram()
    {
        using var counter = new GpuCounter(@"\Process V2(*)\Working Set - Private");
        if (!counter.TryRead(out var samples) && counter.IsPriming) counter.TryRead(out samples);
        var found = new Dictionary<int, long>();
        foreach (var s in samples)
            if (int.TryParse(s.Instance.AsSpan(s.Instance.LastIndexOf(':') + 1), out int id) && double.IsFinite(s.Percent) && s.Percent >= 0) found[id] = (long)s.Percent;
        return found;
    }

    public static StartupEntry[] Startup()
    {
        var found = new List<StartupEntry>();
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var machine32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        AddRun(found, user, user, "Run", "This user", StartupPlace.UserRun);
        AddRun(found, machine, machine, "Run", "All users");
        AddRun(found, machine32, machine, "Run32", "All users");
        AddFolder(found, Environment.SpecialFolder.Startup, user, "This user", StartupPlace.UserFolder);
        AddFolder(found, Environment.SpecialFolder.CommonStartup, machine, "All users");
        using var packages = user.OpenSubKey(StoreTasks);
        foreach (var family in packages?.GetSubKeyNames() ?? [])
        {
            using var package = packages!.OpenSubKey(family);
            foreach (var task in package?.GetSubKeyNames() ?? [])
            {
                using var key = package!.OpenSubKey(task);
                if (key?.GetValue("State") is not int state) continue;
                if (!Installed(family)) break;
                string name = family.Split('_')[0];
                found.Add(new(Guid.TryParse(task, out _) ? name : $"{name} ({task})", "Store app", OptimizeLogic.Task(state)));
            }
        }
        return OptimizeLogic.Sort(found);
    }

    public static OptionalApp[] OptionalApps() => OptimizeLogic.Candidates.Where(a => Installed(a.Family)).ToArray();

    private static void AddRun(List<StartupEntry> found, RegistryKey root, RegistryKey approvedRoot, string approvedName, string source, StartupPlace? place = null)
    {
        using var run = root.OpenSubKey(Run);
        using var approved = approvedRoot.OpenSubKey(ApprovedRoot + approvedName);
        foreach (var name in run?.GetValueNames() ?? [])
            if (!string.IsNullOrWhiteSpace(name))
                found.Add(new(OptimizeLogic.FriendlyName(name), source, OptimizeLogic.Approved(approved?.GetValue(name)), place, place == null ? null : name, place is { } own ? new RegistryStartupStore().Target(own, name).App : null));
    }

    private static void AddFolder(List<StartupEntry> found, Environment.SpecialFolder folder, RegistryKey approvedRoot, string source, StartupPlace? place = null)
    {
        string path = Environment.GetFolderPath(folder);
        if (!Directory.Exists(path)) return;
        using var approved = approvedRoot.OpenSubKey(ApprovedRoot + "StartupFolder");
        foreach (var name in Directory.EnumerateFiles(path).Select(f => Path.GetFileName(f)))
            if (!name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                found.Add(new(OptimizeLogic.FriendlyName(name), source, OptimizeLogic.Approved(approved?.GetValue(name)), place, place == null ? null : name, place is { } own ? new RegistryStartupStore().Target(own, name).App : null));
    }

    // Reports packages registered for the current user. 122 means packages were found but no buffer was given.
    private static bool Installed(string family)
    {
        uint count = 0, length = 0;
        int result = GetPackagesByPackageFamily(family, ref count, 0, ref length, 0);
        if (result is not (0 or 122)) throw new Win32Exception(result);
        return count > 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(ref PerformanceInformation info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, nint names, ref uint length, nint buffer);
}
