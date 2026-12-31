using System.Runtime.InteropServices;

namespace PerformanceStudio;

// Total includes time asleep and Awake does not, both in milliseconds. Read this before the counters it goes with.
internal readonly record struct Clock(long Total, long Awake)
{
    public static Clock Now()
    {
        if (!QueryUnbiasedInterruptTime(out ulong awake)) throw new InvalidOperationException("Windows did not report its running time.");
        return new(Environment.TickCount64, (long)(awake / 10000));
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryUnbiasedInterruptTime(out ulong time);
}

// Says when an earlier reading is too old to compare with: the PC slept, or no reading arrived for a minute.
// Sampling is at most 15 seconds apart, even when minimized. Each provider keeps its own.
internal sealed class Continuity
{
    private Clock? _last;
    public bool Broken(Clock now)
    {
        var last = _last;
        _last = now;
        if (last is not { } was) return false;
        long total = now.Total - was.Total, awake = now.Awake - was.Awake;
        return total < 0 || awake < 0 || total > 60000 || total - awake > 1000;
    }
}

// Null means a new starting point was stored and the next reading will have a value.
internal sealed class CpuDelta
{
    private readonly Continuity _continuity = new();
    private (ulong Idle, ulong Kernel, ulong User)? _last;

    public double? Next(ulong idle, ulong kernel, ulong user, Clock now)
    {
        bool broken = _continuity.Broken(now);
        var last = _last;
        _last = (idle, kernel, user);
        if (broken || last is not { } was || idle < was.Idle || kernel < was.Kernel || user < was.User) return null;
        ulong free = idle - was.Idle, total = checked(kernel - was.Kernel + (user - was.User));
        return total == 0 || free > total ? null : Readings.Used(free, total);
    }
}

internal sealed class TrafficDelta
{
    private readonly Continuity _continuity = new();
    private (string Id, long Down, long Up, Clock At)? _last;

    public void Clear() => _last = null;

    public (double Down, double Up)? Next(string id, long down, long up, Clock now)
    {
        bool broken = _continuity.Broken(now);
        var last = _last;
        _last = (id, down, up, now);
        if (broken || last is not { } was || was.Id != id || down < was.Down || up < was.Up || now.Total <= was.At.Total) return null;
        double seconds = (now.Total - was.At.Total) / 1000d;
        return ((down - was.Down) / seconds, (up - was.Up) / seconds);
    }
}
