using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>
/// Closed-trade attribution for a fully declared synthetic PAPER fixture
/// (17.11/12). Labels categorize reconciled amounts; they never estimate
/// causal effects, skill, returns, suitability, or authorize operation.
/// The existing virtual ledger evaluator remains the calculation authority.
/// </summary>
public static class RacSyntheticPaperAttribution
{
    public sealed record Scope(string Mode, string LedgerSha256, DateTimeOffset StartUtc,
        DateTimeOffset EndUtc, DateTimeOffset EvaluatedUtc);
    public sealed record Tag(Guid PortfolioId, string StrategyVersion, string FactorLabel,
        DateTimeOffset AvailableUtc, PaperStrategyLineage.Reference Reference);
    public sealed record Row(Guid PortfolioId, string Symbol, string StrategyVersion, string FactorLabel,
        int ClosedTrades, decimal GrossPnlBrl, decimal ClosedFeesBrl, decimal RealizedNetPnlBrl,
        decimal ClosedCostBasisBrl);
    public sealed record Report(string Status, IReadOnlyList<Row> Rows, int ClosedTrades, int OpenPositions,
        decimal? GrossPnlBrl, decimal? ClosedFeesBrl, decimal? RealizedNetPnlBrl, decimal? ClosedCostBasisBrl,
        string? EvidenceSha256)
    {
        public bool DeclaredReconciled => Status == "DECLARED_SYNTHETIC_ATTRIBUTION";
        public bool HistoricalCustodyVerified => false;
        public bool CausalityVerified => false;
        public bool RiskChangeAuthorized => false;
        public bool PromotionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Report Evaluate(Scope? scope, IReadOnlyList<PaperFill>? fills,
        IReadOnlyList<PaperPosition>? positions, IReadOnlyList<Tag>? tags)
    {
        static Report Block(string status) => new(status, Array.Empty<Row>(), 0, 0,
            null, null, null, null, null);
        if (scope is null || scope.Mode != RacPatrimonialSimulation.SyntheticMode ||
            !ValidDigest(scope.LedgerSha256) || scope.StartUtc == default ||
            scope.EndUtc <= scope.StartUtc || scope.EvaluatedUtc < scope.EndUtc ||
            scope.EndUtc - scope.StartUtc > TimeSpan.FromDays(366))
            return Block("INVALID_SCOPE");
        scope = scope with
        {
            StartUtc = scope.StartUtc.ToUniversalTime(), EndUtc = scope.EndUtc.ToUniversalTime(),
            EvaluatedUtc = scope.EvaluatedUtc.ToUniversalTime()
        };
        if (fills is null || positions is null || fills.Count > PaperLedgerAssessment.MaxFills ||
            positions.Count > RacMarketSymbols.Supported.Length ||
            fills.Any(x => x is null) || positions.Any(x => x is null))
            return Block("LEDGER_NOT_RECONCILED");

        // Freeze private copies of mutable virtual ledger rows once; do not
        // retag or modify caller records and do not query a live ledger.
        var ledgerFills = fills.Select(CloneFill).ToArray();
        var ledgerPositions = positions.Select(ClonePosition).ToArray();
        if (ledgerFills.Any(x => x.ExecutedUtc < scope.StartUtc || x.ExecutedUtc >= scope.EndUtc ||
                x.SignalClosedUtc == default || x.SignalClosedUtc > x.ExecutedUtc) ||
            ledgerPositions.Any(x => x.OpenedUtc < scope.StartUtc || x.OpenedUtc >= scope.EndUtc ||
                x.SignalClosedUtc == default || x.SignalClosedUtc > x.OpenedUtc))
            return Block("FILL_OUTSIDE_EVIDENCE_WINDOW");
        // Bound strings included in content digests; no private text is exposed
        // by this contract; unsupported/malformed ledger rows fail closed.
        if (ledgerFills.Any(x => x.Reason is null || x.Reason.Length > 512 ||
                x.Symbol is null || x.Symbol.Length > 32 || x.Side is null || x.Side.Length > 4) ||
            ledgerPositions.Any(x => x.Symbol is null || x.Symbol.Length > 32))
            return Block("LEDGER_NOT_RECONCILED");

        var whole = PaperLedgerAssessment.Evaluate(ledgerFills, ledgerPositions);
        if (whole.Status != "RECONCILED_CLOSED_TRADES")
            return Block("LEDGER_NOT_RECONCILED");

        if (tags is null || tags.Count != ledgerFills.Length ||
            tags.Any(x => x is null || x.Reference is null || x.PortfolioId == Guid.Empty ||
                !ValidLabel(x.StrategyVersion) || !ValidLabel(x.FactorLabel)))
            return Block("LABELS_INCOMPLETE_OR_CONFLICTING");
        var byId = new Dictionary<long, Tag>();
        foreach (var tag in tags)
            if (!byId.TryAdd(tag.Reference.Id, tag with { AvailableUtc = tag.AvailableUtc.ToUniversalTime() }))
                return Block("LABELS_INCOMPLETE_OR_CONFLICTING");
        if (!byId.Keys.ToHashSet().SetEquals(ledgerFills.Select(x => x.Id)))
            return Block("LABELS_INCOMPLETE_OR_CONFLICTING");

        foreach (var fill in ledgerFills)
        {
            var tag = byId[fill.Id];
            if (tag.AvailableUtc < fill.ExecutedUtc || tag.AvailableUtc > scope.EvaluatedUtc)
                return Block("LABEL_OUTSIDE_EVIDENCE_WINDOW");
            if (tag.Reference != PaperStrategyLineage.Bind(scope.LedgerSha256, fill))
                return Block("FILL_REFERENCE_MISMATCH");
        }

        // The existing whole-ledger assessment has already checked the single
        // open position per asset and closed pair matching. Reconstruct exactly
        // those closed pairs and never attach open valuation to realized P&L.
        var open = new Dictionary<string, PaperFill>(StringComparer.Ordinal);
        var groups = new Dictionary<(Guid Portfolio, string Symbol, string Strategy, string Factor), List<PaperFill>>();
        foreach (var fill in ledgerFills.OrderBy(x => x.Id))
        {
            if (fill.Side == "BUY")
            {
                open.Add(fill.Symbol, fill);
                continue;
            }
            var entry = open[fill.Symbol];
            open.Remove(fill.Symbol);
            var before = byId[entry.Id];
            var after = byId[fill.Id];
            if (before.PortfolioId != after.PortfolioId ||
                before.StrategyVersion != after.StrategyVersion || before.FactorLabel != after.FactorLabel)
                return Block("PAIR_LABEL_MISMATCH");
            var key = (before.PortfolioId, fill.Symbol, before.StrategyVersion, before.FactorLabel);
            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups.Add(key, group);
            }
            group.Add(entry);
            group.Add(fill);
        }

        // Open rows are a count only; do not reinterpret inconsistent position
        // chronology as an as-of snapshot of another period.
        foreach (var position in ledgerPositions)
            if (!open.TryGetValue(position.Symbol, out var entry) ||
                position.OpenedUtc != entry.ExecutedUtc || position.SignalClosedUtc != entry.SignalClosedUtc)
                return Block("LEDGER_NOT_RECONCILED");

        var rows = new List<Row>();
        try
        {
            foreach (var group in groups.OrderBy(x => x.Key.Portfolio).ThenBy(x => x.Key.Symbol, StringComparer.Ordinal)
                .ThenBy(x => x.Key.Strategy, StringComparer.Ordinal).ThenBy(x => x.Key.Factor, StringComparer.Ordinal))
            {
                var evaluated = PaperLedgerAssessment.Evaluate(group.Value, []);
                if (evaluated.Status != "RECONCILED_CLOSED_TRADES" || evaluated.GrossPnlBrl is null ||
                    evaluated.ClosedFeesBrl is null || evaluated.RealizedNetPnlBrl is null ||
                    evaluated.ClosedCostBasisBrl is null)
                    return Block("GROUP_LEDGER_NOT_RECONCILED");
                rows.Add(new(group.Key.Portfolio, group.Key.Symbol, group.Key.Strategy, group.Key.Factor,
                    evaluated.ClosedTrades, evaluated.GrossPnlBrl.Value, evaluated.ClosedFeesBrl.Value,
                    evaluated.RealizedNetPnlBrl.Value, evaluated.ClosedCostBasisBrl.Value));
            }
            // Keep the existing ledger reconciliation tolerance within each
            // assessment; require exact conservation of its calculated totals
            // across the partition. No new arithmetic policy or netting layer.
            if (rows.Sum(x => x.ClosedTrades) != whole.ClosedTrades ||
                rows.Sum(x => x.GrossPnlBrl) != whole.GrossPnlBrl ||
                rows.Sum(x => x.ClosedFeesBrl) != whole.ClosedFeesBrl ||
                rows.Sum(x => x.RealizedNetPnlBrl) != whole.RealizedNetPnlBrl ||
                rows.Sum(x => x.ClosedCostBasisBrl) != whole.ClosedCostBasisBrl)
                return Block("ATTRIBUTION_TOTALS_MISMATCH");
        }
        catch (OverflowException)
        {
            return Block("ATTRIBUTION_TOTALS_MISMATCH");
        }

        // Canonical digest binds labels, exact content references, interval and
        // open-position declarations. It is not authenticated capture or proof
        // that a factor or strategy label caused a result.
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_PAPER_ATTRIBUTION_V1", Scope = scope,
            Tags = byId.OrderBy(x => x.Key).Select(x => x.Value),
            OpenPositions = ledgerPositions.OrderBy(x => x.Symbol, StringComparer.Ordinal)
                .Select(x => PaperStrategyLineage.Bind(scope.LedgerSha256, x)),
            Rows = rows
        })));
        return new("DECLARED_SYNTHETIC_ATTRIBUTION", rows.AsReadOnly(), whole.ClosedTrades, whole.OpenPositions,
            whole.GrossPnlBrl, whole.ClosedFeesBrl, whole.RealizedNetPnlBrl, whole.ClosedCostBasisBrl, digest);
    }

    private static PaperFill CloneFill(PaperFill row) => new()
    {
        Id = row.Id, Symbol = row.Symbol, Side = row.Side, Reason = row.Reason,
        Quantity = row.Quantity, PriceBrl = row.PriceBrl, FeeBrl = row.FeeBrl,
        RealizedPnlBrl = row.RealizedPnlBrl, ExecutedUtc = row.ExecutedUtc.ToUniversalTime(),
        SignalClosedUtc = row.SignalClosedUtc.ToUniversalTime()
    };

    private static PaperPosition ClonePosition(PaperPosition row) => new()
    {
        Id = row.Id, Symbol = row.Symbol, Quantity = row.Quantity, EntryPriceBrl = row.EntryPriceBrl,
        StopPriceBrl = row.StopPriceBrl, EntryFeeBrl = row.EntryFeeBrl, LastPriceBrl = row.LastPriceBrl,
        OpenedUtc = row.OpenedUtc.ToUniversalTime(), SignalClosedUtc = row.SignalClosedUtc.ToUniversalTime()
    };

    private static bool ValidDigest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F') && value.Any(c => c != '0');

    private static bool ValidLabel(string? value) => value is { Length: > 0 and <= 80 } &&
        value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.');
}
