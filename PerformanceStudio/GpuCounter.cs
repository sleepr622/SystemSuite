using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PerformanceStudio;

// Reads any per-instance Windows counter. The default is GPU engine use.
internal sealed class GpuCounter(string path = @"\GPU Engine(*)\Utilization Percentage") : IDisposable
{
    private const uint FormatDouble = 0x200, MoreData = 0x800007D2;
    private IntPtr _query, _counter;
    private bool _primed;
    public bool IsPriming { get; private set; }

    public bool TryRead(out List<GpuEngineSample> samples)
    {
        samples = new();
        IsPriming = false;
        if (_query == IntPtr.Zero && !Open()) return false;
        if (PdhCollectQueryData(_query) != 0) { Dispose(); return false; }
        if (!_primed) { _primed = true; IsPriming = true; return false; }
        uint bytes = 0, count = 0;
        var status = PdhGetFormattedCounterArray(_counter, FormatDouble, ref bytes, ref count, IntPtr.Zero);
        if (status != MoreData || bytes == 0 || bytes > 32 * 1024 * 1024) return false;
        var buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArray(_counter, FormatDouble, ref bytes, ref count, buffer) != 0) return false;
            int stride = Marshal.SizeOf<CounterItem>();
            if (count > bytes / (uint)stride) return false;
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(IntPtr.Add(buffer, i * stride));
                if (item.Value.Status > 1) continue;
                var name = Marshal.PtrToStringUni(item.Name);
                if (name != null) samples.Add(new(name, item.Value.Value));
            }
            return true;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private bool Open()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return false; }
        if (PdhAddEnglishCounter(_query, path, IntPtr.Zero, out _counter) == 0) return true;
        Dispose();
        return false;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = _counter = IntPtr.Zero;
        _primed = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue { public uint Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem { public IntPtr Name; public CounterValue Value; }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, ref uint count, IntPtr buffer);
}