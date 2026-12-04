using RAC.Api;
using RAC.Application;
using RAC.Domain;

namespace RAC.Api.Services;

// The PAPER engine is one process, not twelve independent workers.
// Only completed, persisted symbol evaluations count as activity.
public sealed class RacPaperTraderHeartbeat
{
    private readonly RacAgentHeartbeatMonitor monitor;
    private readonly IReadOnlyDictionary<string,string> identities;

    public RacPaperTraderHeartbeat(RacAgentHeartbeatMonitor monitor)
    {
        this.monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        identities = RacOrganization.InitialTradingAgents.ToDictionary(
            x => x.Name + "USDT", x => x.Id, StringComparer.Ordinal);
        if (identities.Count != RacMarketSymbols.Supported.Length ||
            RacMarketSymbols.Supported.Any(x => !identities.ContainsKey(x)))
            throw new InvalidOperationException("PAPER symbols do not match trader registry.");
    }

    public void CommitSucceeded(IReadOnlyCollection<string> evaluatedSymbols)
    {
        ArgumentNullException.ThrowIfNull(evaluatedSymbols);
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var symbol in evaluatedSymbols)
        {
            if (!unique.Add(symbol) || !identities.ContainsKey(symbol))
                throw new ArgumentException("Unknown or duplicate PAPER symbol.", nameof(evaluatedSymbols));
        }
        foreach (var symbol in unique)
        {
            var id = identities[symbol];
            monitor.ReportStarted(id);
            monitor.ReportSucceeded(id);
        }
    }

    public RacAgentHeartbeatMonitor.Snapshot Read(string symbol)
    {
        if (!identities.TryGetValue(symbol, out var id))
            throw new ArgumentException("Unsupported PAPER trader symbol.", nameof(symbol));
        return monitor.Read(id);
    }
}
