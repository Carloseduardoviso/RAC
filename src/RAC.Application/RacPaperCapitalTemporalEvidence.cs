using RAC.Domain;

namespace RAC.Application;

/// <summary>
/// Temporal coherence of the Stage12 virtual-capital checkpoint only.
/// Complements, never replaces, PaperLedgerAssessment's monetary reconciliation.
/// No market data, authorization, recommendation or change to financial controls.
/// </summary>
public static class RacPaperCapitalTemporalEvidence
{
    public static bool Matches(DateTimeOffset checkpointUtc,IReadOnlyList<PaperFill> fills,
        IReadOnlyList<PaperPosition> positions)
    {
        // Check bounds before enumerating evidence. All published fill/signal
        // instants must be present at the same account checkpoint.
        if(checkpointUtc==default||fills.Count>PaperLedgerAssessment.MaxFills||
            positions.Count>RacMarketSymbols.Supported.Length||
            fills.Any(x=>x is null||x.ExecutedUtc==default||x.SignalClosedUtc==default||
                x.ExecutedUtc>checkpointUtc||x.SignalClosedUtc>x.ExecutedUtc)||
            positions.Any(x=>x is null||x.OpenedUtc==default||x.SignalClosedUtc==default||
                x.OpenedUtc>checkpointUtc||x.SignalClosedUtc>x.OpenedUtc))
            return false;

        // Writer creates a position and its entry fill with identical instants
        // in one checkpoint. The monetary ledger pairs by ID; the most recent
        // fill for each open position must therefore be its unmatched BUY.
        // Never infer a historic open/signal timestamp merely from matching
        // quantities and prices. DateTimeOffset equality compares instants.
        foreach(var position in positions)
        {
            var entry=fills.Where(x=>string.Equals(x.Symbol,position.Symbol,StringComparison.Ordinal))
                .MaxBy(x=>x.Id);
            if(entry is null||entry.Side!="BUY"||entry.ExecutedUtc!=position.OpenedUtc||
                entry.SignalClosedUtc!=position.SignalClosedUtc)
                return false;
        }
        return true;
    }
}
