using System;
using System.Collections.Generic;
using System.Linq;

namespace PerformanceStudio;

// Only operational Ethernet and Wi-Fi candidates are supplied. No addresses are retained.
internal sealed record AdapterChoice(string Id, string Name, string Description, bool HasGateway)
{
    private bool IsVirtual =>
        Name.StartsWith("Local Area Connection*", StringComparison.OrdinalIgnoreCase) ||
        Name.StartsWith("vEthernet (", StringComparison.OrdinalIgnoreCase) ||
        Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
        Description.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) ||
        Description.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
        Description.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase);

    internal static AdapterChoice? Select(IEnumerable<AdapterChoice> active, string? current, string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return active.FirstOrDefault(x => x.Name.Equals(requested.Trim(), StringComparison.OrdinalIgnoreCase));
        return active.OrderByDescending(x => x.HasGateway)
            .ThenBy(x => x.IsVirtual)
            .ThenByDescending(x => x.Id == current)
            .ThenBy(x => x.Id, StringComparer.Ordinal).FirstOrDefault();
    }
}
