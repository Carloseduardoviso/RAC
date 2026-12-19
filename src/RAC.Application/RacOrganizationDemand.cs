namespace RAC.Application;

/// <summary>Pure capacity planning; never creates agents or authorizes trading.</summary>
public static class RacOrganizationDemand
{
    public sealed record Workload(string Role, string? Asset, int PendingTasks, int CapacityPerAgent, string? ReportId = null);
    public sealed record Member(string Id, string Role, string State, string? Asset);
    public sealed record Gap(string Role, string? Asset, long PendingTasks, long AvailableCapacity, long MissingAgents, long PendingAgents = 0);

    public static IReadOnlyList<Gap> Detect(IEnumerable<Workload> workloads, IEnumerable<Member> members)
    {
        ArgumentNullException.ThrowIfNull(workloads);
        ArgumentNullException.ThrowIfNull(members);
        var existing = members.Distinct().ToArray();
        var reports = workloads.ToArray();
        var identified = reports.Where(x => x.ReportId is not null).Distinct().ToArray();
        if (identified.Any(x => string.IsNullOrWhiteSpace(x.ReportId)) || identified.GroupBy(x => x.ReportId, StringComparer.Ordinal).Any(g => g.Count() > 1))
            throw new ArgumentException("Invalid or conflicting report identity.", nameof(workloads));
        var requests = reports.Where(x => x.ReportId is null).Concat(identified).ToArray();
        if (requests.Any(x => x.PendingTasks < 0 || x.CapacityPerAgent <= 0))
            throw new ArgumentOutOfRangeException(nameof(workloads), "Invalid workload.");
        if (requests.Any(x => !SupportedRole(x.Role)))
            throw new ArgumentException("Unsupported competency.", nameof(workloads));
        if (existing.Any(x => string.IsNullOrWhiteSpace(x.Id) || string.IsNullOrWhiteSpace(x.Role)))
            throw new ArgumentException("Invalid member.", nameof(members));

        if (existing.GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new ArgumentException("Conflicting member identity.", nameof(members));

        return requests.GroupBy(x => (x.Role, Asset: NormalizeAsset(x.Role, x.Asset)))
            .OrderBy(g => g.Key.Role, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Asset, StringComparer.Ordinal)
            .Select(g =>
            {
                // Use the most conservative capacity when reports disagree.
                var unit = g.Min(x => x.CapacityPerAgent);
                var pending = g.Sum(x => (long)x.PendingTasks);
                var active = existing.Count(x => x.Role == g.Key.Role &&
                    x.State == "REGISTERED" && NormalizeAsset(x.Role, x.Asset) == g.Key.Asset);
                var available = (long)active * unit;
                var deficit = Math.Max(0L, pending - available);
                var proposed = existing.Count(x => x.Role == g.Key.Role && x.State == "PENDING_HOMOLOGATION" && NormalizeAsset(x.Role, x.Asset) == g.Key.Asset); return new Gap(g.Key.Role, g.Key.Asset, pending, available, Math.Max(0L, (deficit + unit - 1) / unit - proposed), proposed);
            })
            .Where(x => x.MissingAgents > 0)
            .ToArray();
    }

    private static bool SupportedRole(string role) => role is
        "MARKET_DISCOVERY" or "QUANTITATIVE_RESEARCH" or "CAPITAL_ANALYSIS" or
        "LIQUIDITY_COST_ANALYSIS" or "AUDIT" or "EXCHANGE_HEALTH" or "PAPER_TRADING";

    internal static string? NormalizeAsset(string role, string? asset)
    {
        if (role != "PAPER_TRADING")
        {
            if (asset is not null) throw new ArgumentException("Asset is only supported for PAPER_TRADING.");
            return null;
        }
        if (string.IsNullOrWhiteSpace(asset))
            throw new ArgumentException("Trading demand requires an asset.");
        var normalized = asset.Trim().ToUpperInvariant();
        if (normalized.Length > 20 || normalized.Any(c => !(char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c))))
            throw new ArgumentException("Invalid asset.");
        return normalized;
    }
}
