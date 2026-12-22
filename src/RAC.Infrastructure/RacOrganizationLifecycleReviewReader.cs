using Microsoft.EntityFrameworkCore;
using RAC.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RAC.Infrastructure;

// Read-only integration of archived proposal custody, current demand validation
// and a hypothetical training plan. The historical hash is not an approval.
public sealed class RacOrganizationLifecycleReviewReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Snapshot(string ProposalSha256,string ProposedMemberId,string Status,string MemberState,
        string ArchivedDemandSha256,string CurrentDemandSha256,RacOrganizationTrainingPolicy.Plan TrainingPlan,
        RacOrganizationTrainingExercise.Report Exercise)
    {
        public bool IndependentEvidenceVerified=>false;
        public bool RegistrationAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Snapshot> InspectAsync(string proposalSha256,CancellationToken ct)
    {
        if(!ValidDigest(proposalSha256))throw new ArgumentException("Invalid proposal digest.",nameof(proposalSha256));
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var stored=await db.OrganizationLeadershipProposalEvidence.AsNoTracking()
            .SingleOrDefaultAsync(x=>x.ProposalSha256==proposalSha256&&x.EvidenceJson.Length<=65536,ct);
        if(stored is null||stored.ProposalSha256!=proposalSha256||stored.State!="PENDING_HOMOLOGATION"||
            stored.RecordedUtc>DateTimeOffset.UtcNow||Hash(stored.EvidenceJson)!=proposalSha256)
            throw new InvalidOperationException("Missing or inconsistent archived proposal.");
        var demand=await db.OrganizationLeadershipDemandEvidence.AsNoTracking()
            .SingleOrDefaultAsync(x=>x.EvidenceSha256==stored.DemandEvidenceSha256&&x.EvidenceJson.Length<=8388608,ct);
        if(demand is null||demand.EvidenceSha256!=stored.DemandEvidenceSha256||demand.RecordedUtc>stored.RecordedUtc||
            Hash(demand.EvidenceJson)!=stored.DemandEvidenceSha256)
            throw new InvalidOperationException("Missing or inconsistent archived demand.");

        var request=ParseRequest(stored.EvidenceJson);
        if(request.Id!=stored.ProposedMemberId||request.DemandEvidenceSha256!=stored.DemandEvidenceSha256)
            throw new InvalidOperationException("Archived proposal metadata mismatch.");
        RacOrganizationLeadershipProposalReader.ValidateRequest(request);

        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==request.Id,ct);
        if(member is not null&&member.Id!=request.Id)
            throw new InvalidOperationException("Conflicting registered proposal identity.");
        var (current,_)=await RacOrganizationLeadershipDemandReader.ReadWithinTransactionAsync(db,
            request.MaxDirectReports,request.MaxOutstandingTasks,ct);
        string status;
        if(member is not null)status="MEMBER_EXISTS_REVIEW_REQUIRED";
        else if(current.EvidenceSha256!=stored.DemandEvidenceSha256)status="STALE_DEMAND";
        else
        {
            // Reuse the complete proposal preflight in this same read transaction.
            // A different department configuration or ineligible supervisor must
            // never be presented as the historical proposal still being current.
            try
            {
                var (evaluated,json)=await RacOrganizationLeadershipProposalReader.ReadWithinTransactionAsync(db,request,ct);
                status=evaluated.ProposalSha256==proposalSha256&&json==stored.EvidenceJson
                    ?"CURRENT_PROPOSAL_ONLY":"PROPOSAL_NOT_CURRENT";
            }
            catch(InvalidOperationException){status="PROPOSAL_NOT_CURRENT";}
        }

        // This is a plan for the historical proposed role, not a claim about
        // a real member or a registered executor. No simulated training approval.
        var plan=RacOrganizationTrainingPolicy.Create(request.Id,request.Role);
        var exercise=RacOrganizationTrainingExercise.Run(plan);
        await tx.CommitAsync(ct);
        return new(proposalSha256,request.Id,status,member?.State??"NOT_REGISTERED",
            stored.DemandEvidenceSha256,current.EvidenceSha256,plan,exercise);
    }

    private static RacOrganizationLeadershipProposalReader.Request ParseRequest(string json)
    {
        try
        {
            using var document=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=32,AllowDuplicateProperties=false});
            var root=document.RootElement;
            string[] required=["Schema","Request","Department","Name","RolesJson","Supervisor","State"];
            if(root.ValueKind!=JsonValueKind.Object||!root.EnumerateObject().Select(x=>x.Name)
                .ToHashSet(StringComparer.Ordinal).SetEquals(required)||
                root.GetProperty("Schema").GetString()!="RAC_LEADERSHIP_PROPOSAL_V1"||
                root.GetProperty("State").GetString()!="PENDING_HOMOLOGATION"||
                root.GetProperty("Supervisor").ValueKind!=JsonValueKind.Object)
                throw new InvalidOperationException("Invalid archived proposal schema.");
            var options=new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
            var request=root.GetProperty("Request").Deserialize<RacOrganizationLeadershipProposalReader.Request>(options);
            if(request is null||root.GetProperty("Department").GetString()!=request.DepartmentId||
                root.GetProperty("Name").ValueKind!=JsonValueKind.String||root.GetProperty("RolesJson").ValueKind!=JsonValueKind.String)
                throw new InvalidOperationException("Invalid archived proposal request.");
            return request;
        }
        catch(JsonException ex){throw new InvalidOperationException("Invalid archived proposal JSON.",ex);}
    }

    private static bool ValidDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash(string json)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
}
