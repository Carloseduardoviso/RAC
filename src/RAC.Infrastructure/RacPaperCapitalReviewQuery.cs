using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

/// <summary>
/// Minimal owner-facing projection of the coherent PAPER ledger. No caller
/// declaration, approval, projection, credential, account identifiers or execution.
/// Authentication must precede the call; owner ambiguity is checked by the reader.
/// </summary>
public sealed class RacPaperCapitalReviewQuery(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Summary(string Mode, string Currency, string Status,
        DateTimeOffset AsOfUtc, DateTimeOffset? AccountUpdatedUtc, bool? RiskLocked,
        decimal? CashBrl, decimal? TotalContributionsBrl, bool LedgerReconciled,
        int? FillCount, int? ClosedTrades, decimal? RealizedNetProfitBrl, decimal? ClosedFeesBrl)
    {
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool RiskIncreaseAuthorized => false;
        public bool IndependentReviewAuthenticated => false;
    }

    public async Task<Summary?> ReadAsync(Guid authenticatedOwnerId, CancellationToken ct)
    {
        if (authenticatedOwnerId == Guid.Empty) return null;
        var reader = new RacPaperCapitalReinvestmentReader(factory);
        var result = await reader.ReadOwnerAsync(authenticatedOwnerId, DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5), ct);
        if (result.Status == "PAPER_OWNER_UNRESOLVED") return null;
        bool reconciled = result.Ledger?.Status == "RECONCILED_CLOSED_TRADES" &&
            result.Ledger.RealizedNetPnlBrl is not null && result.CashBrl is not null &&
            result.TotalContributionsBrl is not null;
        return new("PAPER", "BRL", result.Status, result.AsOfUtc, result.AccountUpdatedUtc,
            result.RiskLocked, reconciled ? result.CashBrl : null,
            reconciled ? result.TotalContributionsBrl : null, reconciled,
            reconciled ? result.Ledger!.FillCount : null,
            reconciled ? result.Ledger!.ClosedTrades : null,
            reconciled ? result.Ledger!.RealizedNetPnlBrl : null,
            reconciled ? result.Ledger!.ClosedFeesBrl : null);
    }
}
