using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Infrastructure;

// Consultative succession planning tied to a consistent SQL snapshot. This
// never mutates members, hierarchy, access, history, positions or tasks.
public sealed class RacOrganizationSuccessionReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Reassignment(string MemberId,string PreviousSupervisorId,string ProposedSupervisorId);
    public sealed record HistoryMetadata(long TaskCount,long MessageCount,long CollectiveReferences,long LifecycleEvents,
        DateTimeOffset? LatestTaskUtc,DateTimeOffset? LatestMessageUtc,DateTimeOffset? LatestCollectiveUtc,DateTimeOffset? LatestLifecycleUtc);
    public sealed record Snapshot(string Reason,RacOrganizationDrainReader.Snapshot Outgoing,RacOrganizationDrainReader.Snapshot Successor,
        HistoryMetadata History,string SuccessorTrainingPlanId,long TrainingDeclarationCount,string? LatestTrainingDeclarationStatus,
        IReadOnlyList<Reassignment> ProposedReassignments,string EvidenceSha256)
    {
        public bool MemoryContinuityVerified=>false;
        public bool SuccessorHomologated=>false;
        public bool TransferAuthorized=>false;
        public bool DeactivationAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Snapshot> ReadAsync(string outgoingId,string successorId,CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outgoingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(successorId);
        if(outgoingId.Length>80||successorId.Length>80)throw new ArgumentException("Invalid succession identity.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var members=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).Take(10001).ToListAsync(ct);
        if(members.Count>10000)throw new InvalidOperationException("Succession hierarchy capacity exceeded.");
        var graph=members.Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)).ToArray();
        RacOrganizationHierarchy.Validate(graph);
        var outgoing=members.SingleOrDefault(x=>x.Id==outgoingId)??throw new InvalidOperationException("Unknown outgoing member.");
        var successor=members.SingleOrDefault(x=>x.Id==successorId)??throw new InvalidOperationException("Unknown successor member.");
        var outgoingDrain=await RacOrganizationDrainReader.ReadWithinTransactionAsync(db,outgoingId,ct);
        var successorDrain=await RacOrganizationDrainReader.ReadWithinTransactionAsync(db,successorId,ct);

        // Counts and latest timestamps are metadata, not proof that a backup or
        // successor memory handoff was verified. No message or collective memory body read.
        var tasks=db.AgentTasks.AsNoTracking().Where(x=>x.Leader==outgoingId||x.Specialist==outgoingId);
        var messages=db.AgentMessages.AsNoTracking().Where(x=>x.Sender==outgoingId||x.Recipient==outgoingId);
        var collective=db.CollectiveMemory.AsNoTracking().Where(x=>x.RegisteredBy==outgoingId);
        var lifecycle=db.OrganizationLifecycle.AsNoTracking().Where(x=>x.MemberId==outgoingId);
        var history=new HistoryMetadata(await tasks.LongCountAsync(ct),await messages.LongCountAsync(ct),
            await collective.LongCountAsync(ct),await lifecycle.LongCountAsync(ct),
            await tasks.MaxAsync(x=>(DateTimeOffset?)x.UpdatedUtc,ct),
            await messages.MaxAsync(x=>(DateTimeOffset?)x.CreatedUtc,ct),
            await collective.MaxAsync(x=>(DateTimeOffset?)x.CreatedUtc,ct),
            await lifecycle.MaxAsync(x=>(DateTimeOffset?)x.RecordedUtc,ct));
        var plan=RacOrganizationTrainingPolicy.Create(successor.Id,successor.Role);
        var declarations=db.OrganizationTrainingAssessments.AsNoTracking()
            .Where(x=>x.MemberId==successor.Id&&x.PlanId==plan.PlanId);
        var count=await declarations.LongCountAsync(ct);
        // Limit the training declaration envelope before materializing it. DATALENGTH
        // counts trailing whitespace too; no message or memory content is read.
        var latestRows=await declarations.OrderByDescending(x=>x.RecordedUtc).ThenBy(x=>x.AssessmentSha256)
            .Take(2).Select(x=>new RacOrganizationTrainingAssessmentRecord {
                AssessmentSha256=x.AssessmentSha256,MemberId=x.MemberId,PlanId=x.PlanId,
                SubmittedById=x.SubmittedById,AssessmentStatus=x.AssessmentStatus,
                VerificationStatus=x.VerificationStatus,RecordedUtc=x.RecordedUtc,
                EvidenceJson=EF.Functions.DataLength(x.EvidenceJson)<=RacOrganizationTrainingDeclarationIntegrity.MaxJsonChars*2
                    ?x.EvidenceJson:""
            }).ToListAsync(ct);
        var latest=latestRows.FirstOrDefault();
        var ambiguous=latestRows.Count==2&&latestRows[0].RecordedUtc==latestRows[1].RecordedUtc;
        string? latestStatus=null;
        if(ambiguous)latestStatus="AMBIGUOUS_DECLARATION";
        else if(latest is not null)
            latestStatus=RacOrganizationTrainingDeclarationIntegrity.Inspect(plan,latest,DateTimeOffset.UtcNow).AssessmentStatus;

        var reassignment=new List<Reassignment>();
        string reason;
        // The drain reader's direct-report guard is retained for deactivation.
        // Succession may construct a hypothetical graph only after raw tasks,
        // positions and essential-role restrictions are independently checked.
        var drain=RacOrganizationDrainPolicy.Evaluate(outgoing.Id,outgoing.Essential,outgoingDrain.PendingTasks,outgoingDrain.OpenPositions);
        if(outgoing.Id==successor.Id)reason="DISTINCT_SUCCESSOR_REQUIRED";
        else if(!drain.EligibleForReview)reason=drain.State;
        else if(outgoing.State is not ("REGISTERED" or "ACTIVE" or "DRAINING"))reason="OUTGOING_STATE_NOT_ELIGIBLE";
        else if(!Compatible(outgoing,successor))reason="SUCCESSOR_ROLE_OR_ASSET_MISMATCH";
        else if(successor.Essential||RacOrganization.Leaders.Any(x=>x.Id==successor.Id)||
            successor.State is not ("REGISTERED" or "ACTIVE"))reason="SUCCESSOR_STATE_NOT_ELIGIBLE";
        else if(successorDrain.PendingTasks>0||successorDrain.OpenPositions is null or >0)
            reason="SUCCESSOR_CAPACITY_EVIDENCE_REQUIRED";
        else if(latestStatus is "INVALID_DECLARATION" or "AMBIGUOUS_DECLARATION")
            reason="SUCCESSOR_TRAINING_EVIDENCE_INVALID";
        else
        {
            var proposed=graph.Select(x=>x.ReportsTo==outgoingId?x with{ReportsTo=successorId}:x).ToArray();
            try
            {
                RacOrganizationHierarchy.Validate(proposed);
                reassignment.AddRange(graph.Where(x=>x.ReportsTo==outgoingId).OrderBy(x=>x.Id,StringComparer.Ordinal)
                    .Select(x=>new Reassignment(x.Id,outgoingId,successorId)));
                // Neither metadata counts nor authenticated declarations verify
                // training/continuity. Never pass true based on these records.
                reason=RacOrganizationSuccessionPolicy.Evaluate(outgoingId,successorId,outgoing.Essential,
                    outgoingDrain.PendingTasks,outgoingDrain.OpenPositions,false,false).Reason;
            }
            catch(ArgumentException){reason="SUCCESSION_GRAPH_INVALID";reassignment.Clear();}
        }

        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            Schema="RAC_SUCCESSION_METADATA_V2",Reason=reason,Outgoing=outgoingDrain,Successor=successorDrain,
            Hierarchy=members.OrderBy(x=>x.Id,StringComparer.Ordinal).Select(x=>new{x.Id,x.Role,x.Asset,x.ReportsTo,x.State,x.Essential,x.Version}),
            History=history,SuccessorPlanId=plan.PlanId,TrainingDeclarationCount=count,
            LatestTrainingDeclarationStatus=latestStatus,
            LatestTrainingDeclarations=latestRows.Select(x=>new{x.AssessmentSha256,x.AssessmentStatus,x.VerificationStatus,x.RecordedUtc}),
            ProposedReassignments=reassignment
        })));
        await tx.CommitAsync(ct);
        return new(reason,outgoingDrain,successorDrain,history,plan.PlanId,count,latestStatus,
            reassignment.AsReadOnly(),digest);
    }

    private static bool Compatible(RacOrganizationMember outgoing,RacOrganizationMember successor)
    {
        if(outgoing.Role!=successor.Role)return false;
        if(outgoing.Role=="PAPER_TRADING")
        {
            var asset=RacOrganizationPaperAsset.Resolve(outgoing.Asset);
            return asset is not null&&asset==RacOrganizationPaperAsset.Resolve(successor.Asset);
        }
        return outgoing.Asset is null&&successor.Asset is null;
    }
}
