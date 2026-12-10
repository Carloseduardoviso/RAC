using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;
namespace RAC.Api.Services;

// Records a recommendation only; never changes account or order state.
public sealed class PaperRecoveryDecisionService(IDbContextFactory<RacDbContext> factory, IAuthorizationService authorization)
{
    public sealed record Decision(string Recommendation, string Justification, string AccountVersion);
    public async Task RecordAsync(ClaimsPrincipal principal, Decision decision, CancellationToken ct)
    {
        var reviewer=principal.Identity?.Name;
        if(principal.Identity?.IsAuthenticated!=true || string.IsNullOrWhiteSpace(reviewer) ||
           !(await authorization.AuthorizeAsync(principal,null,"RacRiskReviewer")).Succeeded)
            throw new UnauthorizedAccessException();
        if(decision.Recommendation is not ("KEEP_LOCKED" or "REQUEST_RECOVERY_REVIEW") ||
           string.IsNullOrWhiteSpace(decision.Justification) || decision.Justification.Trim().Length<20 ||
           decision.Justification.Length>500)
            throw new ArgumentException("Invalid recommendation or justification.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var account=await db.PaperAccounts.AsNoTracking().SingleAsync(x=>x.Id==1,ct);
        if(account.Running || !account.RiskLocked || Convert.ToBase64String(account.RowVersion)!=decision.AccountVersion)
            throw new InvalidOperationException("Review snapshot changed.");
        var positions=await db.PaperPositions.AsNoTracking()
            .OrderBy(x=>x.Id)
            .Select(x=>new { x.Id, x.Symbol, x.Quantity, x.StopPriceBrl })
            .ToArrayAsync(ct);
        var testnet=await db.TestnetExecutionStates.AsNoTracking()
            .SingleOrDefaultAsync(x=>x.Id==1,ct);
        var testnetOrders=await db.TestnetOrders.CountAsync(ct);
        // Refuse advice when TESTNET activity or invalid positions make the snapshot unsafe.
        if (testnet?.Enabled == true || testnetOrders != 0)
            throw new InvalidOperationException("Testnet activity prevents PAPER recovery review.");
        if (positions.Any(x => x.Quantity <= 0m || string.IsNullOrWhiteSpace(x.Symbol)))
            throw new InvalidOperationException("Invalid PAPER position evidence.");
        db.AuditEvents.Add(new AuditEvent { EventType="PAPER_RECOVERY_DECISION",
            Description=JsonSerializer.Serialize(new {
                reviewer, reviewerId=principal.FindFirst(ClaimTypes.NameIdentifier)?.Value,
                decision.Recommendation, justification=decision.Justification.Trim(),
                decision.AccountVersion, accountId=account.Id,
                paperRunning=account.Running, paperRiskLocked=account.RiskLocked,
                riskReason=account.RiskReason, positions,
                testnetEnabled=testnet?.Enabled??false, testnetOrders,
                unlockPermitted=false, executionAuthorized=false }) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
