using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Api.Services;

/// <summary>
/// Authenticated, read-only PAPER incident dossier. It cannot review, unlock,
/// restart, close positions, or submit any order. Values are persisted snapshots,
/// not live executable quotes. Never inject an order client here.
/// </summary>
public sealed class PaperRiskReviewService(IDbContextFactory<RacDbContext> factory, BinancePortfolioPricesClient? prices = null)
{
    public sealed record PositionEvidence(string Symbol, decimal Quantity,
        decimal EntryPriceBrl, decimal LastPriceBrl, decimal StopPriceBrl,
        DateTimeOffset OpenedUtc, decimal LastRecordedValueBrl);
    public sealed record IncidentEvidence(string Type, string Description, DateTimeOffset CreatedUtc);
    public sealed record CurrentRiskEvidence(decimal MarkBrl, decimal EquityBrl, bool StopBreached, string? RiskReason, DateTimeOffset QuoteUtc);
    public sealed record ReviewDossier(
        string Mode, string Status, bool PaperRunning, bool PaperRiskLocked, string AccountVersion,
        bool ReviewApproved, bool UnlockPermitted, bool RealOrdersEnabled,
        bool TestnetOrdersEnabled, string RiskReason, DateTimeOffset ObservedUtc,
        DateTimeOffset? LastPaperCycleUtc, bool ValuationStale,
        decimal CashBrl, decimal LastRecordedEquityBrl,
        decimal? DailyLossPercent, decimal? DrawdownPercent,
        int Fills, int BuyFills, int SellFills,
        int TestnetOrders, bool TestnetEnabled,
        IReadOnlyList<PositionEvidence> Positions,
        IReadOnlyList<IncidentEvidence> Incidents,
        string RequiredNextStep, PaperStopRecovery.Preview? RecoveryPreview = null, CurrentRiskEvidence? CurrentRisk = null, string RecoveryRecommendation = "REFRESH_EVIDENCE");

    public async Task<ReviewDossier> SnapshotAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var account = await db.PaperAccounts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == 1, ct);
        var positions = await db.PaperPositions.AsNoTracking()
            .OrderBy(x => x.Symbol).ToArrayAsync(ct);
        var fills = await db.PaperFills.AsNoTracking()
            .GroupBy(x => x.Side)
            .Select(x => new { Side = x.Key, Count = x.Count() })
            .ToListAsync(ct);
        var alerts = await db.AuditEvents.AsNoTracking()
            .Where(x => x.EventType == "PAPER_RISK_LOCK")
            .OrderByDescending(x => x.CreatedUtc).Take(5)
            .Select(x => new IncidentEvidence(x.EventType, x.Description, x.CreatedUtc))
            .ToArrayAsync(ct);
        var decisions = await db.AuditEvents.AsNoTracking()
            .Where(x => x.EventType == "PAPER_RECOVERY_DECISION")
            .OrderByDescending(x => x.CreatedUtc).Take(5)
            .Select(x => new IncidentEvidence(x.EventType, x.Description, x.CreatedUtc))
            .ToArrayAsync(ct);
        var testnet = await db.TestnetExecutionStates.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == 1, ct);
        var testnetOrders = await db.TestnetOrders.CountAsync(ct);
        var buyFills = fills.Where(x => x.Side == "BUY").Sum(x => x.Count);
        var sellFills = fills.Where(x => x.Side == "SELL").Sum(x => x.Count);
        var stale = account?.LastCycleUtc is not { } last ||
            last > now || now - last > TimeSpan.FromMinutes(5);
        PaperStopRecovery.Preview? preview = null;
        CurrentRiskEvidence? currentRisk = null;
        if (prices is not null && account is { Running: false, RiskLocked: true } &&
            positions.Length == 1 && testnetOrders == 0 && testnet?.Enabled != true)
        {
            try
            {
                var batch = await prices.GetPricesAsync(ct);
                var p = positions[0];
                if (batch.Prices.TryGetValue(p.Symbol, out var quote) &&
                    batch.Prices.TryGetValue("USDTBRL", out var rate))
                {
                    var risk = PaperRecoveryRiskAssessment.Assess(
                        account.CashBrl,p.Quantity,p.StopPriceBrl,quote,rate,
                        account.DailyStartEquityBrl,account.PeakEquityBrl,
                        batch.ObservedUtc,DateTimeOffset.UtcNow);
                    currentRisk = new(risk.MarkBrl,risk.EquityBrl,risk.StopBreached,
                        risk.RiskReason,batch.ObservedUtc);
                    if (risk.StopBreached)
                        preview = PaperStopRecovery.Calculate(false, true,
                            new(p.Id,p.Symbol,p.Quantity,p.EntryPriceBrl,p.EntryFeeBrl,p.StopPriceBrl),
                            account.CashBrl,quote,rate,batch.ObservedUtc,DateTimeOffset.UtcNow);
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested &&
                e is HttpRequestException or InvalidOperationException or FormatException or
                    System.Text.Json.JsonException or OperationCanceledException or OverflowException)
            {
                // No preview on invalid or unavailable market evidence.
            }
        }
        return new ReviewDossier(
            Mode: "READ_ONLY_PAPER_RISK_REVIEW",
            Status: account is null ? "ACCOUNT_MISSING" :
                account.RiskLocked ? "MANUAL_REVIEW_REQUIRED" :
                "NO_ACTIVE_PAPER_LOCK",
            PaperRunning: account?.Running ?? false,
            PaperRiskLocked: account?.RiskLocked ?? false,
            AccountVersion: account is null ? string.Empty : Convert.ToBase64String(account.RowVersion),
            ReviewApproved: false, UnlockPermitted: false,
            RealOrdersEnabled: false, TestnetOrdersEnabled: false,
            RiskReason: account?.RiskReason ?? "Conta PAPER indisponível.",
            ObservedUtc: now, LastPaperCycleUtc: account?.LastCycleUtc,
            ValuationStale: stale,
            CashBrl: account?.CashBrl ?? 0m,
            LastRecordedEquityBrl: account?.LastEquityBrl ?? 0m,
            DailyLossPercent: account is null ? null :
                PaperRiskDiagnostics.DailyLossPercent(
                    account.LastEquityBrl, account.DailyStartEquityBrl),
            DrawdownPercent: account is null ? null :
                PaperRiskDiagnostics.DailyLossPercent(
                    account.LastEquityBrl, account.PeakEquityBrl),
            Fills: fills.Sum(x => x.Count), BuyFills: buyFills,
            SellFills: sellFills, TestnetOrders: testnetOrders,
            TestnetEnabled: testnet?.Enabled ?? false,
            Positions: positions.Select(x => new PositionEvidence(
                x.Symbol, x.Quantity, x.EntryPriceBrl, x.LastPriceBrl,
                x.StopPriceBrl, x.OpenedUtc, x.Quantity * x.LastPriceBrl)).ToArray(),
            Incidents: alerts.Concat(decisions).OrderByDescending(x => x.CreatedUtc).ToArray(),
            RequiredNextStep: "Investigar incidente e posição; revisão humana com justificativa. Esta rota não desbloqueia PAPER.", RecoveryPreview: preview, CurrentRisk: currentRisk,
            RecoveryRecommendation: account is { Running: false, RiskLocked: true } ? PaperRecoveryPlan.Recommend(currentRisk is null ? null : new(currentRisk.MarkBrl,currentRisk.EquityBrl,currentRisk.StopBreached,currentRisk.RiskReason)) : "NO_ACTIVE_RECOVERY");
    }
}
