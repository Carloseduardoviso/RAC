using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace RAC.Infrastructure;

// Append-only declarations submitted by an authenticated RAC account.
// Never verifies external evidence or authorizes provisioning, activation or trading.
public sealed class RacOrganizationHumanApprovalStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Declaration(
        RacOrganizationFactory.Proposal Proposal,string DeclaredRole,
        string EvidenceReference,bool Approved);
    public sealed record Receipt(
        Guid Id,string VerificationStatus,bool RegistrationAuthorized,bool TradingAuthorized);

    public async Task<Receipt> RecordAsync(ClaimsPrincipal principal,Declaration request,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Proposal);
        if(principal.Identity?.IsAuthenticated!=true ||
            !Guid.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value,out var subject) ||
            subject==Guid.Empty)
            throw new UnauthorizedAccessException("Authenticated RAC identity required.");
        var role=principal.FindFirst(ClaimTypes.Role)?.Value;
        if(request.DeclaredRole is not ("OWNER" or "RESEARCH" or "RISK") ||
            (request.DeclaredRole=="OWNER" && role!=RacRoles.Administrator) ||
            (request.DeclaredRole!="OWNER" && role is not (RacRoles.Administrator or RacRoles.RiskReviewer)))
            throw new UnauthorizedAccessException("Role not permitted for declaration.");
        if(string.IsNullOrWhiteSpace(request.EvidenceReference) ||
            request.EvidenceReference.Length>128 ||
            request.EvidenceReference.Any(char.IsControl))
            throw new ArgumentException("Invalid evidence reference.");
        var expected=RacOrganizationFactory.Create(
            request.Proposal.Id,request.Proposal.Name,request.Proposal.Role,request.Proposal.Asset);
        if(expected!=request.Proposal)
            throw new ArgumentException("Modified proposal.");
        var canonical=string.Join("|",expected.Id,expected.Name,expected.Role,
            expected.ReportsTo,expected.State,expected.TradingAuthorized,expected.Asset??"");
        var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==subject,ct);
        if(user is null || !user.Enabled || user.Role!=role ||
            !string.Equals(user.UserName,principal.Identity.Name,StringComparison.Ordinal))
            throw new UnauthorizedAccessException("RAC account changed or disabled.");
        var prior=await db.OrganizationHumanApprovals.AsNoTracking()
            .Where(x=>x.ProposalId==expected.Id).ToListAsync(ct);
        if(prior.Any(x=>x.SubmittedById==subject))
            throw new InvalidOperationException("Actor already declared for this proposal.");
        if(prior.Any(x=>x.ProposalSha256!=digest))
            throw new InvalidOperationException("Proposal changed after declaration.");
        if(prior.Any(x=>string.Equals(x.EvidenceReference.Trim(),
            request.EvidenceReference.Trim(),StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Evidence reference already used.");
        var row=new RacOrganizationHumanApprovalRecord{
            Id=Guid.NewGuid(),ProposalId=expected.Id,ProposalSha256=digest,
            SubmittedById=subject,DeclaredRole=request.DeclaredRole,
            EvidenceReference=request.EvidenceReference.Trim(),DeclaredApproved=request.Approved,
            VerificationStatus="DECLARED_UNVERIFIED",RecordedUtc=DateTimeOffset.UtcNow
        };
        db.OrganizationHumanApprovals.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(row.Id,row.VerificationStatus,false,false);
    }
}
