using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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
    public sealed record Receipt(bool Recorded, bool Duplicate);
    public async Task<Receipt> RecordAsync(ClaimsPrincipal principal, Decision decision, CancellationToken ct)
    {
        var reviewer=principal.Identity?.Name;
        var reviewerId=principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if(principal.Identity?.IsAuthenticated!=true || string.IsNullOrWhiteSpace(reviewer) ||
           string.IsNullOrWhiteSpace(reviewerId) ||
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
        var justification = decision.Justification.Trim();
        // Identical decisions from the same authenticated reviewer are one logical
        // request for a given account version. Distinct reviewers remain independent.
        var idempotencyKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { reviewerId, decision.AccountVersion,
                decision.Recommendation, justification }))));
        var auditDescription = JsonSerializer.Serialize(new {
            reviewer, reviewerId, decision.Recommendation, justification,
            decision.AccountVersion, accountId=account.Id,
            paperRunning=account.Running, paperRiskLocked=account.RiskLocked,
            riskReason=account.RiskReason, positions,
            testnetEnabled=testnet?.Enabled??false, testnetOrders,
            unlockPermitted=false, executionAuthorized=false, idempotencyKey });
        // AuditEvents.Description is nvarchar(4000): reject, never silently truncate.
        if (auditDescription.Length > 4000)
            throw new InvalidOperationException("PAPER recovery evidence exceeds audit storage limit.");
        // Lock the audit table while checking duplicates to serialize competing reviewers.
        // This operation has no financial side effects.
        if (await db.AuditEvents.FromSqlRaw("SELECT * FROM rac.AuditEvents WITH (UPDLOCK, HOLDLOCK)")
            .AsNoTracking().AnyAsync(x =>
            x.EventType == "PAPER_RECOVERY_DECISION" &&
            x.Description.Contains(idempotencyKey), ct))
            return new Receipt(Recorded: true, Duplicate: true);
        db.AuditEvents.Add(new AuditEvent { EventType="PAPER_RECOVERY_DECISION",
            Description=auditDescription });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new Receipt(Recorded: true, Duplicate: false);
    }
}
