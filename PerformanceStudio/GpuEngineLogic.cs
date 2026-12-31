using System;
using System.Collections.Generic;
using System.Globalization;

namespace PerformanceStudio;

internal readonly record struct GpuLuid(uint High, uint Low);
internal readonly record struct GpuEngineKey(GpuLuid Adapter, uint Physical, uint Engine);
internal readonly record struct GpuEngineSample(string Instance, double Percent);

internal static class GpuEngineLogic
{
    public static bool TryParse(string? instance, out GpuEngineKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(instance)) return false;
        var p = instance.Split('_');
        if (p.Length < 11) return false;
        if (!p[0].Equals("pid", StringComparison.OrdinalIgnoreCase) || !p[2].Equals("luid", StringComparison.OrdinalIgnoreCase)) return false;
        if (!p[5].Equals("phys", StringComparison.OrdinalIgnoreCase) || !p[7].Equals("eng", StringComparison.OrdinalIgnoreCase)) return false;
        if (!p[9].Equals("engtype", StringComparison.OrdinalIgnoreCase) || p[10].Length == 0) return false;
        if (!uint.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out _)) return false;
        if (!p[3].StartsWith("0x", StringComparison.OrdinalIgnoreCase) || !p[4].StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return false;
        if (!uint.TryParse(p[3].AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint high)) return false;
        if (!uint.TryParse(p[4].AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint low)) return false;
        if (!uint.TryParse(p[6], NumberStyles.None, CultureInfo.InvariantCulture, out uint physical)) return false;
        if (!uint.TryParse(p[8], NumberStyles.None, CultureInfo.InvariantCulture, out uint engine)) return false;
        key = new(new(high, low), physical, engine);
        return true;
    }

    public static Dictionary<GpuLuid, double> Aggregate(IEnumerable<GpuEngineSample> samples)
    {
        var engines = new Dictionary<GpuEngineKey, double>();
        foreach (var sample in samples)
        {
            if (!double.IsFinite(sample.Percent) || sample.Percent < 0 || !TryParse(sample.Instance, out var key)) continue;
            engines.TryGetValue(key, out var total);
            engines[key] = total + sample.Percent;
        }
        var result = new Dictionary<GpuLuid, double>();
        foreach (var pair in engines)
        {
            result.TryGetValue(pair.Key.Adapter, out var previous);
            result[pair.Key.Adapter] = Math.Max(previous, Math.Min(100, pair.Value));
        }
        return result;
    }
}