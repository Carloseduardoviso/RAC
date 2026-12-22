using RAC.Domain;

namespace RAC.Application;

/// <summary>Read-only reconciliation of the complete virtual fill ledger.
/// Prices contain the modeled execution impact. Entry and exit fees are counted once.
/// No position is created and no broker interaction is performed.</summary>
public static class PaperLedgerAssessment
{
    public const int MaxFills = 20000;
    private const decimal MonetaryToleranceBrl = 0.01m;

    public sealed record Result(string Status, int FillCount, int ClosedTrades,
        int WinningTrades, int LosingTrades, int BreakevenTrades, int OpenPositions,
        decimal? GrossPnlBrl, decimal? ClosedFeesBrl, decimal? RealizedNetPnlBrl,
        decimal? ClosedCostBasisBrl, decimal? ReturnOnClosedCostBasisPct,
        string[] Reasons);

    public static Result Evaluate(IReadOnlyList<PaperFill> fills, IReadOnlyList<PaperPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(fills);
        ArgumentNullException.ThrowIfNull(positions);
        Result Block(string status, string reason) =>
            new(status, fills.Count, 0, 0, 0, 0, positions.Count, null, null, null,
                null, null, [reason]);

        if (fills.Count > MaxFills)
            return Block("INCOMPLETE_LEDGER", "LEDGER_READ_LIMIT_EXCEEDED");
        if (positions.Count > RacMarketSymbols.Supported.Length)
            return Block("INCONSISTENT_LEDGER", "POSITION_LIMIT_INCONSISTENT");

        var open = new Dictionary<string, PaperFill>(StringComparer.Ordinal);
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<long>();
        decimal gross = 0m, fees = 0m, capital = 0m, recordedNet = 0m;
        int closed = 0, wins = 0, losses = 0, breakeven = 0;
        try
        {
            foreach (var fill in fills.OrderBy(f => f.Id))
            {
                if (fill.Id <= 0 || !ids.Add(fill.Id) ||
                    !RacMarketSymbols.IsSupported(fill.Symbol) || fill.Quantity <= 0m ||
                    fill.PriceBrl <= 0m || fill.FeeBrl < 0m)
                    return Block("INCONSISTENT_LEDGER", "INVALID_OR_DUPLICATE_FILL");

                if (fill.Side == "BUY")
                {
                    if (fill.RealizedPnlBrl is not null || !open.TryAdd(fill.Symbol, fill))
                        return Block("INCONSISTENT_LEDGER", "UNEXPECTED_OPEN_ENTRY");
                    continue;
                }
                if (fill.Side != "SELL" || !open.Remove(fill.Symbol, out var entry) ||
                    fill.ExecutedUtc < entry.ExecutedUtc || fill.Quantity != entry.Quantity ||
                    fill.RealizedPnlBrl is null)
                    return Block("INCONSISTENT_LEDGER", "UNMATCHED_OR_INCOMPLETE_EXIT");

                var purchase = entry.Quantity * entry.PriceBrl;
                var sale = fill.Quantity * fill.PriceBrl;
                var pairFees = entry.FeeBrl + fill.FeeBrl;
                var pairGross = sale - purchase;
                var pairNet = pairGross - pairFees;
                // Storage rounds individual decimal amounts. A cent is the maximum
                // reconciliation tolerance in BRL, not proof of audit immutability.
                if (Math.Abs(pairNet - fill.RealizedPnlBrl.Value) > MonetaryToleranceBrl)
                    return Block("INCONSISTENT_LEDGER", "REALIZED_PNL_MISMATCH");

                gross += pairGross;
                fees += pairFees;
                capital += purchase + entry.FeeBrl;
                recordedNet += fill.RealizedPnlBrl.Value;
                closed++;
                if (pairNet > 0m) wins++;
                else if (pairNet < 0m) losses++;
                else breakeven++;
            }

            if (open.Count != positions.Count)
                return Block("INCONSISTENT_LEDGER", "OPEN_POSITION_LEDGER_MISMATCH");
            foreach (var p in positions)
            {
                if (!symbols.Add(p.Symbol) || !open.TryGetValue(p.Symbol, out var entry) ||
                    p.Quantity != entry.Quantity || p.EntryPriceBrl != entry.PriceBrl ||
                    p.EntryFeeBrl != entry.FeeBrl)
                    return Block("INCONSISTENT_LEDGER", "OPEN_POSITION_LEDGER_MISMATCH");
            }

            if (closed == 0)
                return Block("NO_CLOSED_TRADES", "NO_REALIZED_RETURN");
            var net = gross - fees;
            if (Math.Abs(net - recordedNet) > MonetaryToleranceBrl)
                return Block("INCONSISTENT_LEDGER", "AGGREGATE_REALIZED_PNL_MISMATCH");
            return new("RECONCILED_CLOSED_TRADES", fills.Count, closed, wins, losses,
                breakeven, positions.Count, gross, fees, net, capital,
                capital > 0m ? net / capital * 100m : null, []);
        }
        catch (OverflowException)
        {
            return Block("INCONSISTENT_LEDGER", "NUMERIC_RANGE_EXCEEDED");
        }
    }
}