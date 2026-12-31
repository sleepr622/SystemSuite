using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace PerformanceStudio;

internal sealed class Temperatures
{
    // Windows SDK d3dkmthk.h, x64. Enumerating returns open adapter handles.
    [StructLayout(LayoutKind.Sequential)]
    private struct Enumeration { public uint Count; public nint Entries; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Query { public uint Handle, Kind; public nint Data; public uint Size; }

    [DllImport("gdi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int D3DKMTEnumAdapters2(ref Enumeration list);
    [DllImport("gdi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int D3DKMTQueryAdapterInfo(ref Query query);
    [DllImport("gdi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int D3DKMTCloseAdapter(ref uint handle);

    internal static double? Celsius(double c) => c is > 0 and <= 150 ? c : null;
    internal record struct Sample(string Key,string Name,bool Cpu,double Value,long Age=0);
    private static List<Sample> WindowsGpu()
    {
        var rows = new List<Sample>();
        const int capacity = 64, stride = 20;
        var list = new Enumeration { Count = capacity, Entries = Marshal.AllocHGlobal(capacity * stride) };
        try
        {
            if (D3DKMTEnumAdapters2(ref list) != 0) return rows;
            try
            {
                var data = Marshal.AllocHGlobal(64);
                try
                {
                    for (int i=0; i<Math.Min(list.Count,capacity); i++)
                    {
                        uint handle = (uint)Marshal.ReadInt32(list.Entries, i*stride);
                        var q = new Query { Handle=handle, Kind=62, Size=64, Data=data };
                        Marshal.WriteInt32(data,0,0); // physical index 0
                        Marshal.WriteInt32(data,56,0);
                        if (D3DKMTQueryAdapterInfo(ref q)!=0 ||
                            Celsius(Marshal.ReadInt32(data,56)/10d) is not double c) continue;
                        q.Kind=31;
                        q.Size=28;
                        Marshal.WriteInt32(data,0,0);
                        var vendor = D3DKMTQueryAdapterInfo(ref q)==0 ? Marshal.ReadInt32(data,4) : 0;
                        string name=vendor switch { 0x1002=>"AMD",0x8086=>"Intel",0x10de=>"NVIDIA",_=>"Windows" };
                        long luid=Marshal.ReadInt64(list.Entries,i*stride+4);
                        rows.Add(new($"win:{luid}",$"GPU · {name} adapter {i+1}",false,c));
                    }
                }
                finally { Marshal.FreeHGlobal(data); }
            }
            finally
            {
                for (int i=0; i<Math.Min(list.Count,capacity); i++)
                {
                    uint handle=(uint)Marshal.ReadInt32(list.Entries,i*stride);
                    if (handle!=0) D3DKMTCloseAdapter(ref handle);
                }
            }
        }
        finally { Marshal.FreeHGlobal(list.Entries); }
        return rows;
    }

    // Optional HWiNFO SM2 v1 or v2. Version 2 keeps the v1 field offsets and appends to each entry.
    // Returns the bytes needed to cover every reading, or 0 if the header is unusable.
    private const int MaxRead=4194304;
    internal static int Extent(ReadOnlySpan<byte> b,long capacity)
    {
        if (b.Length<44 || BitConverter.ToUInt32(b) is not (0x48576953 or 0x53695748)
            || BitConverter.ToInt32(b[4..]) is not (1 or 2)) return 0;
        int start=BitConverter.ToInt32(b[32..]), size=BitConverter.ToInt32(b[36..]), count=BitConverter.ToInt32(b[40..]);
        if (start<44 || size<316 || count is <1 or >8192) return 0;
        long end=start+(long)size*count;
        return end<=capacity && end<=MaxRead ? (int)end : 0;
    }

    // Use only original labels, never a thermal zone or an inferred CPU value.
    internal static Sample[] Parse(ReadOnlySpan<byte> b,long now)
    {
        if (Extent(b,b.Length)==0) return [];
        long poll=BitConverter.ToInt64(b[12..]);
        if (poll<now-10 || poll>now+2) return [];
        int start=BitConverter.ToInt32(b[32..]), size=BitConverter.ToInt32(b[36..]), count=BitConverter.ToInt32(b[40..]);
        var rows=new List<Sample>();
        for(int i=0;i<count && rows.Count<12;i++)
        {
            var r=b.Slice(start+i*size,size);
            if(BitConverter.ToInt32(r)!=1) continue;
            int group=BitConverter.ToInt32(r[4..]);
            if(group is <0 or >8192) continue;
            string label=Field(r.Slice(12,128));
            if(label is not ("CPU Package" or "CPU (Tctl/Tdie)" or "CPU Die (average)" or "GPU Temperature" or "GPU Hot Spot Temperature" or "GPU Hotspot Temperature")) continue;
            if(Field(r.Slice(268,16)) is not ("°C" or "C" or "Â°C")) continue;
            if(Celsius(BitConverter.ToDouble(r[284..])) is double c)
                rows.Add(new($"hw:{group}:{BitConverter.ToUInt32(r[8..])}:{label}",$"{label} · HWiNFO {group}",
                    label.StartsWith("CPU",StringComparison.Ordinal),c,Math.Max(0,now-poll)));
        }
        return rows.ToArray();
    }
    private static string Field(ReadOnlySpan<byte> s)
    {
        int n=s.IndexOf((byte)0);
        return Encoding.Latin1.GetString(n<0?s:s[..n]);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Sample[] Shared()
    {
        using var file=MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read);
        using var view=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
        if(view.Capacity<44) return [];
        return Stable((target,count)=>view.ReadArray(0,target,0,count),view.Capacity,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    // HWiNFO can update while we read. Use the data only if two copies in a row are identical, and retry once.
    // HWiNFO 8.60 maps about 15.5 MiB, so copy only the part that holds readings.
    internal static Sample[] Stable(Func<byte[],int,int> copy,long capacity,long now)
    {
        var pool=System.Buffers.ArrayPool<byte>.Shared;
        var header=new byte[44];
        for(int attempt=0;attempt<2;attempt++)
        {
            if(attempt>0) Thread.Sleep(5);
            int need=copy(header,header.Length)==header.Length ? Extent(header,capacity) : 0;
            if(need==0) continue;
            byte[] first=pool.Rent(need), second=pool.Rent(need);
            try
            {
                if(copy(first,need)==need && copy(second,need)==need && first.AsSpan(0,need).SequenceEqual(second.AsSpan(0,need))
                    && first.AsSpan(0,header.Length).SequenceEqual(header)) return Parse(first.AsSpan(0,need),now);
            }
            finally { pool.Return(first,true); pool.Return(second,true); }
        }
        return [];
    }

    // One sampler per window. Monotonic time keeps the window independent of clock changes.
    private readonly Dictionary<string,Queue<(long At,double Value)>> history = new();

    internal Metric Summarize(List<Sample> readings,long now)
    {
        var lines=new List<string>();
        var active=new HashSet<string>();
        foreach(var r in readings)
        {
            if(!active.Add(r.Key)) continue;
            if(!history.TryGetValue(r.Key,out var q)) history[r.Key]=q=new();
            while(q.Count>0 && (now-q.Peek().At>=60000 || q.Count>=128)) q.Dequeue();
            q.Enqueue((now-r.Age*1000,r.Value));
            double peak=q.Max(x=>x.Value);
            string age=r.Age>2 ? $" · {r.Age}s old" : "";
            lines.Add($"{r.Name}    {r.Value:F1} °C    ·    Peak 60s  {peak:F1} °C{age}");
        }
        foreach(var id in history.Keys.Where(id=>!active.Contains(id)).ToArray()) history.Remove(id);
        if(!readings.Any(r=>r.Cpu)) lines.Add("CPU unavailable · Requires a compatible HWiNFO shared reading");
        if(!readings.Any(r=>!r.Cpu)) lines.Add("GPU unavailable · No supported reading");
        return new Metric(active.Count>0?"Ready":"Unavailable",string.Join("\n",lines),DateTime.Now);
    }

    public Metric Read()
    {
        List<Sample> samples=[];
        try { if(OperatingSystem.IsWindows()) samples=WindowsGpu(); }
        catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException) { }
        try { if(OperatingSystem.IsWindows()) samples.AddRange(Shared()); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return Summarize(samples,Environment.TickCount64);
    }
}
