using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;

namespace RAC.Infrastructure;

// Consultative graph preview within the caller's authenticated serializable
// snapshot. No membership, assignment, credential, task or position mutation.
public static class RacOrganizationTransferReader
{
    private const int MaxMembers=10000;
    public sealed class StaleSupervisorException: InvalidOperationException
    {
        public StaleSupervisorException():base("Transfer preview snapshot changed.") {}
    }
    public sealed record Snapshot(string MemberId,string CurrentSupervisorId,string ProposedSupervisorId,string Status,
        int PendingTasks,int? OpenPositions,int DirectReports,string EvidenceSha256)
    {
        public bool IndependentReviewVerified=>false;
        public bool TransferAuthorized=>false;
        public bool PermissionChangeAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static async Task<Snapshot> ReadWithinTransactionAsync(RacDbContext db,string memberId,string expectedSupervisorId,
        string supervisorId,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=IsolationLevel.Serializable)
            throw new InvalidOperationException("Serializable transfer preview transaction required.");
        if(!ValidIdentity(memberId)||!ValidIdentity(expectedSupervisorId)||!ValidIdentity(supervisorId))
            throw new ArgumentException("Invalid transfer preview identity.");
        ct.ThrowIfCancellationRequested();
        // Names are required for existing graph validation only, never returned
        // or included in the projection or hash. No message/history content.
        var members=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).Take(MaxMembers+1)
            .Select(x=>new{x.Id,x.Name,x.Role,x.ReportsTo,x.State,x.Asset,x.Essential,x.Version}).ToListAsync(ct);
        if(members.Count>MaxMembers)throw new InvalidOperationException("Hierarchy capacity exceeded.");
        var graph=members.Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)).ToArray();
        RacOrganizationHierarchy.Validate(graph);
        var member=members.SingleOrDefault(x=>x.Id==memberId);
        var supervisor=members.SingleOrDefault(x=>x.Id==supervisorId);
        if(member is null||supervisor is null)throw new UnauthorizedAccessException("Transfer scope unavailable.");
        if(member.ReportsTo!=expectedSupervisorId)throw new StaleSupervisorException();

        var drain=await RacOrganizationDrainReader.ReadWithinTransactionAsync(db,memberId,ct);
        var graphById=graph.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var founders=RacOrganization.Leaders.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
        string FoundingScope(string id)
        {
            // The existing validator already guarantees an acyclic path to Ana.
            while(!founders.Contains(id))id=graphById[id].ReportsTo!;
            return id;
        }

        string status;
        var drainDecision=RacOrganizationDrainPolicy.Evaluate(memberId,member.Essential,drain.PendingTasks,drain.OpenPositions);
        if(member.Essential||founders.Contains(memberId))status="ESSENTIAL_REVIEW_REQUIRED";
        else if(supervisorId==expectedSupervisorId)status="NO_CHANGE";
        else if(member.State is not ("REGISTERED" or "ACTIVE"))status="MEMBER_STATE_NOT_ELIGIBLE";
        else if(supervisor.State is not ("REGISTERED" or "ACTIVE"))status="SUPERVISOR_STATE_NOT_ELIGIBLE";
        else
        {
            // This is the existing transfer policy applied to the actual stored
            // graph, not a new permission policy. A self-edge or descendant
            // change must be rejected by the policy's full graph validation.
            try
            {
                _=RacOrganizationTransferPolicy.Propose(graph,memberId,supervisorId);
                status=FoundingScope(memberId)!=FoundingScope(supervisorId)?"FOUNDING_SCOPE_MISMATCH":
                    !drainDecision.EligibleForReview?drainDecision.State:
                    drain.DirectReports>0?"DIRECT_REPORTS_REVIEW_REQUIRED":"STRUCTURAL_PREVIEW_REVIEW_REQUIRED";
            }
            catch(ArgumentException){status="INVALID_TRANSFER_GRAPH";}
        }

        ct.ThrowIfCancellationRequested();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_ORGANIZATION_TRANSFER_PREVIEW_V1",MemberId=memberId,ExpectedSupervisorId=expectedSupervisorId,
            ProposedSupervisorId=supervisorId,Status=status,drain.PendingTasks,drain.OpenPositions,drain.DirectReports,
            Hierarchy=members.OrderBy(x=>x.Id,StringComparer.Ordinal).Select(x=>new{x.Id,x.Role,x.ReportsTo,x.State,x.Asset,x.Essential,x.Version})
        })));
        return new(memberId,expectedSupervisorId,supervisorId,status,drain.PendingTasks,drain.OpenPositions,drain.DirectReports,digest);
    }

    private static bool ValidIdentity(string? value)=>value is {Length:>0 and <=80}&&
        (value[0] is >= 'a' and <= 'z' or >= '0' and <= '9')&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
}
