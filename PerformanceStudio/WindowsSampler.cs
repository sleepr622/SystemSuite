using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.IO;
using System.Runtime.InteropServices;

namespace PerformanceStudio;

internal sealed class WindowsSampler
{
    private ulong? _idle, _kernel, _user;
    private string? _adapterId;
    private long _rx, _tx, _adapterAt;
    private readonly string? _simulate = Environment.GetEnvironmentVariable("PERFORMANCE_STUDIO_TEST_FAIL");

    private readonly GpuCounter _gpu = new();
    private readonly object _gpuGate = new();
    private bool _gpuClosed;
    public Metric Gpu() { lock (_gpuGate) return _gpuClosed ? new Metric("Unavailable", "Closed", DateTime.Now) : Guard("gpu", ReadGpu); }
    public void CloseGpu() { lock (_gpuGate) { _gpuClosed = true; _gpu.Dispose(); } }
    private Metric ReadGpu()
    {
        if (!_gpu.TryRead(out var samples)) return new Metric(_gpu.IsPriming ? "Collecting" : "Unavailable", _gpu.IsPriming ? "GPU counters collecting" : "GPU counters unavailable", DateTime.Now);
        var totals = GpuEngineLogic.Aggregate(samples);
        if (totals.Count == 0) return new Metric("Unavailable", "No valid GPU engine instances", DateTime.Now);
        var detail = string.Join(" | ", totals.OrderBy(p => p.Key.High).ThenBy(p => p.Key.Low).Select(p => $"LUID {p.Key.High:X8}:{p.Key.Low:X8} {p.Value:F1}%"));
        return new Metric("Ready", detail, DateTime.Now);
        }
        // One independent caller per provider. CPU and adapter each own their delta state.
    private readonly Temperatures _temperatures = new();
    public Metric Thermals() => Guard("temperature", _temperatures.Read);
    public Metric Cpu() => Guard("cpu", ReadCpu);
    public Metric Memory() => Guard("memory", ReadMemory);
    public Metric Disk() => Guard("disk", ReadDisk);
    public Metric Processes() => Guard("processes", ReadProcesses);
    public volatile string? Requested = Environment.GetEnvironmentVariable("PERFORMANCE_STUDIO_ADAPTER");
    private string? _request;
    private string[] _options = [];
    public Metric Adapter()
    {
        _request = Requested;
        return Guard("adapter", ReadAdapter) with { Options = _options, Request = _request };
    }

    private TimeSpan _cpu;
    private long _last;
    public Metric Overhead() => Guard("overhead", () =>
    {
        using var app = Process.GetCurrentProcess();
        var cpu = app.TotalProcessorTime;
        var now = Stopwatch.GetTimestamp();
        string value = _last == 0 ? "…" :
            $"{100 * (cpu - _cpu).TotalSeconds / Stopwatch.GetElapsedTime(_last, now).TotalSeconds / Environment.ProcessorCount:F2}%";
        _cpu = cpu;
        _last = now;
        return new Metric("Ready", $"Studio   {value} CPU    ·    {app.WorkingSet64 / 1048576d:F1} MiB working set", DateTime.Now);
    });

    private Metric Guard(string provider, Func<Metric> read)
    {
        try
        {
            if (string.Equals(_simulate, provider, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Simulated missing provider");
            return read();
        }
        catch (CollectingException e) { return new Metric("Collecting", e.Message, DateTime.Now); }
        catch (Exception e) { return new Metric("Unavailable", e.Message, DateTime.Now); }
    }

    private Metric ReadCpu()
    {
        if (!GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        ulong i = idle.Value, k = kernel.Value, u = user.Value;
        if (!_idle.HasValue || i < _idle.Value || k < _kernel!.Value || u < _user!.Value)
        {
            _idle = i; _kernel = k; _user = u;
            throw new CollectingException("Waiting for two valid CPU samples.");
        }
        ulong di = i - _idle.Value, dk = k - _kernel!.Value, du = u - _user!.Value;
        _idle = i; _kernel = k; _user = u;
        ulong total = checked(dk + du);
        if (total == 0 || di > total)
            throw new CollectingException("CPU counters have not advanced coherently.");
        return new Metric("Ready", "Total utilization", DateTime.Now, Readings.Used(di,total));
    }

    private Metric ReadMemory()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref m)) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (m.TotalPhys == 0 || m.AvailPhys > m.TotalPhys)
            throw new InvalidOperationException("Physical memory totals are invalid.");
        return new Metric("Ready", $"{GiB(m.TotalPhys - m.AvailPhys):F2} of {GiB(m.TotalPhys):F2} GiB used", DateTime.Now, Readings.Used(m.AvailPhys,m.TotalPhys));
    }

    private Metric ReadDisk()
    {
        string? root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("System drive root is unavailable.");
        if (!GetDiskFreeSpaceEx(root, out _, out ulong total, out ulong free))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (total == 0 || free > total) throw new InvalidOperationException("Drive totals are invalid.");
        return new Metric("Ready", $"{GiB(free):F2} of {GiB(total):F2} GiB free", DateTime.Now, Readings.Used(free,total));
    }

    private Metric ReadProcesses()
    {
        var rows = new TaskRow[5];
        int count = 0;
        int omitted = 0;
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    long bytes = process.WorkingSet64;
                    if (bytes < 0) { omitted++; continue; }
                    if (count < rows.Length || bytes > rows[^1].Bytes)
                        Readings.Insert(rows, ref count, new TaskRow(process.ProcessName, process.Id, bytes));
                }
                catch (Exception) { omitted++; }
            }
        }
        if (count == 0) throw new InvalidOperationException("No working sets available.");
        Array.Resize(ref rows, count);
        return new Metric("Ready", $"{omitted} inaccessible or exited", DateTime.Now, Rows: rows);
    }

    private static bool HasGateway(NetworkInterface nic)
    {
        try { return nic.GetIPProperties().GatewayAddresses.Count > 0; }
        catch (NetworkInformationException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    private Metric ReadAdapter()
    {
        var candidates = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211))
            .ToArray();
        _options = candidates.Select(n => n.Name).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        var selected = AdapterChoice.Select(candidates.Select(n =>
            new AdapterChoice(n.Id, n.Name, n.Description, HasGateway(n))), _adapterId, _request);
        var nic = candidates.FirstOrDefault(n => n.Id == selected?.Id);
        if (nic is null)
        {
            _adapterId = null; _adapterAt = 0;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(_request)
                ? "No active Ethernet or Wi-Fi interface is available."
                : "Requested adapter is missing or disconnected. Choose Auto or another active adapter.");
        }
        IPInterfaceStatistics stats = nic.GetIPStatistics();
        long rx = stats.BytesReceived, tx = stats.BytesSent, now = Stopwatch.GetTimestamp();
        if (rx < 0 || tx < 0) throw new InvalidOperationException("Adapter counters are invalid.");
        if (_adapterId != nic.Id || _adapterAt == 0 || rx < _rx || tx < _tx)
        {
            _adapterId = nic.Id; _rx = rx; _tx = tx; _adapterAt = now;
            throw new CollectingException($"Waiting for two samples from {nic.Name}.");
        }
        double seconds = Stopwatch.GetElapsedTime(_adapterAt, now).TotalSeconds;
        if (seconds <= 0) throw new CollectingException("Waiting for time to advance.");
        var traffic = new Traffic(nic.Name, (rx - _rx) / seconds, (tx - _tx) / seconds);
        _rx = rx; _tx = tx; _adapterAt = now;
        return new Metric("Ready", nic.Name, DateTime.Now, Network: traffic);
    }

    private static double GiB(ulong bytes) => bytes / (1024.0 * 1024 * 1024);

    private sealed class CollectingException : Exception
    {
        public CollectingException(string message) : base(message) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low, High;
        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string root, out ulong available, out ulong total, out ulong free);
}
