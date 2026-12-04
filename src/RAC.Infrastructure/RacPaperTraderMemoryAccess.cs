using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Read-only capability tied to the PAPER service instance and fixed symbol.
// No caller-provided organization member ID is accepted.
public sealed class RacPaperTraderMemoryAccess
{
    private readonly object executor;
    private readonly RacIndividualMemoryReader reader;
    private readonly IReadOnlyDictionary<string,string> identities;

    public RacPaperTraderMemoryAccess(object executor,RacIndividualMemoryReader reader)
    {
        this.executor=executor ?? throw new ArgumentNullException(nameof(executor));
        this.reader=reader ?? throw new ArgumentNullException(nameof(reader));
        identities=RacOrganization.InitialTradingAgents.ToDictionary(
            x=>x.Name+"USDT",x=>x.Id,StringComparer.Ordinal);
        if(identities.Count!=RacMarketSymbols.Supported.Length ||
           RacMarketSymbols.Supported.Any(x=>!identities.ContainsKey(x)))
            throw new InvalidOperationException("PAPER trader registry does not match supported symbols.");
    }

    public async Task<RacIndividualMemoryReader.Snapshot> ReadAsync(
        object caller,string symbol,int limit,CancellationToken ct)
    {
        if(!ReferenceEquals(caller,executor))
            throw new UnauthorizedAccessException("PAPER executor identity mismatch.");
        if(!identities.TryGetValue(symbol,out var memberId))
            throw new ArgumentException("Unsupported PAPER trader symbol.",nameof(symbol));
        return await reader.ReadActiveExecutorSnapshotAsync(memberId,"PAPER_TRADING",limit,ct);
    }
}
