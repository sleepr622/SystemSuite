namespace PerformanceStudio;

internal sealed record Metric(string State, string Detail, DateTime Time,
    double? Percent = null, TaskRow[]? Rows = null, Traffic? Network = null,
    string[]? Options = null, string? Request = null);
internal sealed record Traffic(string Name, double Down, double Up);
internal readonly record struct TaskRow(string Name, int Id, long Bytes);

internal static class Readings
{
    public static string Rate(double bytes, bool bits)
    {
        if (bits) return $"{bytes * 8 / 1_000_000:F3} Mbps";
        return bytes switch
        {
            >= 1073741824 => $"{bytes / 1073741824:F2} GiB/s",
            >= 1048576 => $"{bytes / 1048576:F2} MiB/s",
            >= 1024 => $"{bytes / 1024:F1} KiB/s",
            _ => $"{bytes:F0} B/s"
        };
    }

    public static double Used(ulong free, ulong total)
    {
        if (total == 0 || free > total) throw new ArgumentOutOfRangeException(nameof(total));
        return (total - free) * 100d / total;
    }

    public static void Insert(TaskRow[] best, ref int count, TaskRow item)
    {
        int i = count;
        while (i > 0 && best[i - 1].Bytes < item.Bytes) i--;
        if (i >= best.Length) return;
        if (count < best.Length) count++;
        for (int k = count - 1; k > i; k--) best[k] = best[k - 1];
        best[i] = item;
    }
}
