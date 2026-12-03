using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
namespace RAC.Infrastructure;

// Server-side caller must establish human authorization; no agent endpoint may invoke this.
public sealed class RacHumanScientificDecisionStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacHumanScientificDecision.Result> RecordAsync(Guid memoryId,string evidenceId,RacHumanScientificDecision.Request request,string? humanId,bool humanAuthorized,CancellationToken ct)
    {
        static RacHumanScientificDecision.Result Block(string state)=>new(state,null,null,false,false,false);
        if(!humanAuthorized || string.IsNullOrWhiteSpace(humanId)) return Block("HUMAN_AUTHORIZATION_REQUIRED");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        if(!Guid.TryParseExact(humanId,"D",out var userId)) return Block("HUMAN_AUTHORIZATION_REQUIRED");
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==userId,ct);
        if(user is null || !user.Enabled || user.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer)) return Block("HUMAN_AUTHORIZATION_REQUIRED");
        humanId=userId.ToString("D");
        if(await db.OrganizationMembers.AnyAsync(x=>x.Id==humanId,ct)) return Block("HUMAN_AUTHORIZATION_REQUIRED");
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        if(memory is null || origin is null) return Block("PACKET_NOT_CURRENT");
        var canonical=memory.KnowledgeId is long kid ? "knowledge:"+kid.ToString(System.Globalization.CultureInfo.InvariantCulture) : "execution:"+memory.ExecutionId;
        if(!string.Equals(canonical,evidenceId,StringComparison.Ordinal)) return Block("PACKET_NOT_CURRENT");
        object? source=memory.KnowledgeId is long id ? await db.ResearchKnowledge.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct) : await db.ResearchQuantitativeExecutions.AsNoTracking().SingleOrDefaultAsync(x=>x.ExecutionId==memory.ExecutionId,ct);
        if(source is null) return Block("PACKET_NOT_CURRENT");
        var packet=await RacHumanScientificReviewInspection.PrepareWithinTransactionAsync(db,memoryId,canonical,RacCollectiveReviewBinding.Fingerprint(memory,source),ct);
        var result=RacHumanScientificDecision.Inspect(request,packet,humanId,humanAuthorized);
        if(result.ReviewerId is null) return result;
        if(await db.HumanScientificDecisions.AnyAsync(x=>x.MemoryId==memoryId && x.PacketDigest==packet.Digest && x.HumanReviewerId==humanId,ct)) return Block("DECISION_ALREADY_RECORDED");
        db.HumanScientificDecisions.Add(new RacHumanScientificDecisionRecord {Id=Guid.NewGuid(),MemoryId=memoryId,EvidenceId=canonical,PacketDigest=packet.Digest!,HumanReviewerId=humanId,Decision=request.Decision,Justification=request.Justification,RecordedUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result with {State=request.Decision=="REJECT"?"HUMAN_REJECTION_RECORDED":"HUMAN_REVIEW_ACCEPTANCE_RECORDED"};
    }
}
