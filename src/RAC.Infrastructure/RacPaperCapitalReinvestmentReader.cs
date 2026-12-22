using System.Data;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>
/// Unregistered PAPER-only read adapter for a future capital dashboard.
/// Does not provide a statement, independent approval, projection or execution authority.
/// </summary>
internal sealed class RacPaperCapitalReinvestmentReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Declaration(RacTreasuryAccount Treasury,
        IReadOnlyList<RacTreasuryCommitment> Commitments, bool OptIn,
        decimal ReinvestmentPercent, decimal TotalReserveFloorBrl);

    public sealed record Snapshot(string Status, DateTimeOffset AsOfUtc, DateTimeOffset? AccountUpdatedUtc,
        bool? RiskLocked, decimal? CashBrl, decimal? TotalContributionsBrl,
        PaperLedgerAssessment.Result? Ledger, RacCapitalReinvestmentPlanning.Result? Planning)
    {
        public string Mode => "PAPER";
        public string Currency => "BRL";
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool RiskIncreaseAuthorized => false;
        public bool IndependentReviewAuthenticated => false;
    }

    public Task<Snapshot> ReadAsync(DateTimeOffset asOf, TimeSpan maxAge,
        Declaration? declaration, CancellationToken ct) =>
        ReadCoreAsync(asOf, maxAge, declaration, null, ct);

    // The singleton PAPER account has no owner foreign key. The owner-facing
    // view refuses ambiguity rather than assigning the account to a caller.
    internal Task<Snapshot> ReadOwnerAsync(Guid authenticatedOwnerId, DateTimeOffset asOf,
        TimeSpan maxAge, CancellationToken ct) =>
        ReadCoreAsync(asOf, maxAge, null, authenticatedOwnerId, ct);

    private async Task<Snapshot> ReadCoreAsync(DateTimeOffset asOf, TimeSpan maxAge,
        Declaration? declaration, Guid? authenticatedOwnerId, CancellationToken ct)
    {
        if (asOf == default || maxAge <= TimeSpan.Zero || maxAge > TimeSpan.FromDays(30))
            throw new ArgumentException("Invalid PAPER capital read boundary.");
        asOf = asOf.ToUniversalTime();

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        Snapshot Empty(string status, PaperAccount? account = null, PaperLedgerAssessment.Result? ledger = null) =>
            new(status, asOf, account?.UpdatedUtc, account?.RiskLocked, null, null, ledger, null);

        if (authenticatedOwnerId is { } ownerId)
        {
            // Check ownership ambiguity and current role in the same read
            // transaction, before reading any account/fill/position evidence.
            var administrators = await db.Users.AsNoTracking()
                .Where(u => u.Enabled && u.Role == RacRoles.Administrator)
                .OrderBy(u => u.Id).Select(u => new { u.Id, u.Role }).Take(2).ToArrayAsync(ct);
            if (ownerId == Guid.Empty || administrators.Length != 1 ||
                administrators[0].Id != ownerId || administrators[0].Role != RacRoles.Administrator)
            {
                await tx.CommitAsync(ct);
                return Empty("PAPER_OWNER_UNRESOLVED");
            }
        }

        var accounts = await db.PaperAccounts.AsNoTracking()
            .OrderBy(x => x.Id).Take(2).ToArrayAsync(ct);

        if (accounts.Length == 0)
        {
            await tx.CommitAsync(ct);
            return Empty("PAPER_ACCOUNT_MISSING");
        }
        // Fills and positions lack an account FK. Never attribute an ambiguous
        // multi-account ledger to the singleton PAPER account.
        if (accounts.Length != 1 || accounts[0].Id != 1)
        {
            await tx.CommitAsync(ct);
            return Empty("PAPER_ACCOUNT_AMBIGUOUS");
        }
        var account = accounts[0];
        if (account.UpdatedUtc == default || account.UpdatedUtc > asOf || asOf - account.UpdatedUtc > maxAge)
        {
            await tx.CommitAsync(ct);
            return Empty("CAPITAL_EVIDENCE_STALE", account);
        }

        var positions = await db.PaperPositions.AsNoTracking().OrderBy(x => x.Id)
            .Take(RacMarketSymbols.Supported.Length + 1).ToArrayAsync(ct);
        var fills = await db.PaperFills.AsNoTracking().OrderBy(x => x.Id)
            .Take(PaperLedgerAssessment.MaxFills + 1).ToArrayAsync(ct);
        await tx.CommitAsync(ct);

        // Do not display a truncated ledger or treat unpublished/future records as
        // a coherent snapshot. No claim of rebuilding arbitrary historical account state.
        if (fills.Length > PaperLedgerAssessment.MaxFills)
            return Empty("LEDGER_READ_LIMIT_EXCEEDED", account);
        if (positions.Length > RacMarketSymbols.Supported.Length ||
            fills.Any(x => x.ExecutedUtc == default || x.SignalClosedUtc == default ||
                x.ExecutedUtc > account.UpdatedUtc || x.SignalClosedUtc > x.ExecutedUtc) ||
            positions.Any(x => x.OpenedUtc == default || x.SignalClosedUtc == default ||
                x.OpenedUtc > account.UpdatedUtc || x.SignalClosedUtc > x.OpenedUtc || x.LastPriceBrl <= 0m))
            return Empty("LEDGER_NOT_RECONCILED", account);

        var ledger = PaperLedgerAssessment.Evaluate(fills, positions);
        if (ledger.Status != "RECONCILED_CLOSED_TRADES" || ledger.RealizedNetPnlBrl is null)
            return Empty("LEDGER_NOT_RECONCILED", account, ledger);

        // Existing calculation checks overall equity/PnL reconciliation with
        // zero reinvestment; never manufacture treasury evidence from the balance.
        RafaelGrowthAssessment growth;
        bool riskBlocked;
        try
        {
            growth = RafaelCapitalGrowth.Evaluate(new(account.CashBrl,
                positions.Sum(p => p.Quantity * p.LastPriceBrl),
                positions.Sum(p => p.Quantity * p.EntryPriceBrl + p.EntryFeeBrl),
                account.TotalContributionsBrl, ledger.RealizedNetPnlBrl.Value, account.RiskLocked), 0m);
            if (growth.Status == "RECONCILIATION_REQUIRED" || growth.Equity != account.LastEquityBrl ||
                account.PeakEquityBrl < 0m || account.DailyStartEquityBrl < 0m)
                return Empty("CAPITAL_NOT_RECONCILED", account);
            riskBlocked = account.RiskLocked || PaperRisk.LockReason(
                growth.Equity, account.DailyStartEquityBrl, account.PeakEquityBrl) is not null;
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            return Empty("CAPITAL_NOT_RECONCILED", account);
        }

        Snapshot Report(string status, RacCapitalReinvestmentPlanning.Result? planning = null) =>
            new(status, asOf, account.UpdatedUtc, account.RiskLocked,
                account.CashBrl, account.TotalContributionsBrl, ledger, planning);

        if (declaration is null)
            return Report(riskBlocked ? "RISK_BLOCKED" : "TREASURY_EVIDENCE_REQUIRED");

        // This declared identifier is a local simulation scope only, not a
        // brokerage identity or authenticated statement.
        if (declaration.Treasury is null || declaration.Commitments is null ||
            declaration.Commitments.Count > 10000 ||
            !PaperScope(declaration.Treasury.BrokerId, declaration.Treasury.AccountId, declaration.Treasury.Currency) ||
            declaration.Commitments.Any(c => c is null || !PaperScope(c.BrokerId, c.AccountId, c.Currency)))
            return Report("TREASURY_SCOPE_MISMATCH");

        try
        {
            var planning = RacCapitalReinvestmentPlanning.Evaluate(account, fills, positions,
                declaration.Treasury, declaration.Commitments,
                new(declaration.OptIn, declaration.ReinvestmentPercent, declaration.TotalReserveFloorBrl,
                    IndependentRiskReviewApproved: false), asOf, maxAge, projection: null);
            // Defense in depth: never expose a ceiling or projection through this
            // unauthenticated read adapter, even if the underlying policy changes.
            if (planning.ResearchReinvestmentCeilingBrl != 0m || planning.HypotheticalProjection is not null)
                return Report("REINVESTMENT_REVIEW_REQUIRED");
            return Report(planning.Status, planning);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            return Report("INVALID_TREASURY_DECLARATION");
        }
    }

    private static bool PaperScope(string brokerId, string accountId, string currency) =>
        brokerId == "paper" && accountId == "paper-account-1" && currency == "BRL";
}
