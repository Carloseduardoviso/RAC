using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
namespace RAC.Infrastructure;

// Server-side caller must establish human authorization; no agent endpoint may invoke this.
public sealed class RacHumanScientificDecisionStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed record ReviewQueueItem(Guid MemoryId,string EvidenceId,string RegisteredBy,DateTimeOffset CreatedUtc);
    public async Task<IReadOnlyList<ReviewQueueItem>> ListAsync(Guid userId,int limit,CancellationToken ct)
    {
        if(limit is <1 or >100) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==userId,ct);
        var humanId=userId.ToString("D");
        if(user is null || !user.Enabled || user.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer) || await db.OrganizationMembers.AnyAsync(x=>x.Id==humanId,ct)) throw new UnauthorizedAccessException();
        var rows=await db.CollectiveMemory.AsNoTracking().Where(x=>(x.KnowledgeId!=null && x.ExecutionId==null)||(x.KnowledgeId==null && x.ExecutionId!=null)).OrderByDescending(x=>x.CreatedUtc).ThenByDescending(x=>x.Id).Take(limit).ToListAsync(ct);
        var result=rows.Select(x=>new ReviewQueueItem(x.Id,x.KnowledgeId is long id?"knowledge:"+id.ToString(System.Globalization.CultureInfo.InvariantCulture):"execution:"+x.ExecutionId,x.RegisteredBy,x.CreatedUtc)).ToArray();
        await tx.CommitAsync(ct);
        return result;
    }

    public sealed record ReviewDetails(Guid MemoryId,string EvidenceId,string SourceSha256,RacHumanScientificReviewPacket.Packet Packet,System.Text.Json.JsonElement Source,IReadOnlyList<RacScientificAssessmentRecord> Assessments,IReadOnlyList<RacIndependentReviewerDeclarationRecord> Declarations,IReadOnlyList<RacHumanScientificDecisionRecord> Decisions);
    public async Task<ReviewDetails?> ReadAsync(Guid memoryId,string evidenceId,Guid userId,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==userId,ct);
        var humanId=userId.ToString("D");
        if(user is null || !user.Enabled || user.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer) || await db.OrganizationMembers.AnyAsync(x=>x.Id==humanId,ct)) throw new UnauthorizedAccessException();
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        if(memory is null || origin is null) return null;
        var canonical=memory.KnowledgeId is long kid ? "knowledge:"+kid.ToString(System.Globalization.CultureInfo.InvariantCulture) : "execution:"+memory.ExecutionId;
        if(!string.Equals(canonical,evidenceId,StringComparison.Ordinal)) return null;
        object? source=memory.KnowledgeId is long id ? await db.ResearchKnowledge.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct) : await db.ResearchQuantitativeExecutions.AsNoTracking().SingleOrDefaultAsync(x=>x.ExecutionId==memory.ExecutionId,ct);
        if(source is null) return null;
        var hash=RacCollectiveReviewBinding.Fingerprint(memory,source);
        var packet=await RacHumanScientificReviewInspection.PrepareWithinTransactionAsync(db,memoryId,canonical,hash,ct);
        var assessments=await db.ScientificAssessments.AsNoTracking().Where(x=>x.MemoryId==memoryId && x.EvidenceId==canonical && x.SourceSha256==hash).GroupBy(x=>x.ReviewerId).Select(g=>g.OrderByDescending(x=>x.RecordedUtc).ThenByDescending(x=>x.Id).First()).ToListAsync(ct);
        var declarations=await db.IndependentReviewerDeclarations.AsNoTracking().Where(x=>x.MemoryId==memoryId && x.EvidenceId==canonical && x.SourceSha256==hash).OrderBy(x=>x.Id).ToListAsync(ct);
        var decisions=await db.HumanScientificDecisions.AsNoTracking().Where(x=>x.MemoryId==memoryId && x.EvidenceId==canonical).OrderByDescending(x=>x.RecordedUtc).ThenByDescending(x=>x.Id).Take(100).ToListAsync(ct);
        var details=new ReviewDetails(memoryId,canonical,hash,packet,System.Text.Json.JsonSerializer.SerializeToElement(source),assessments.OrderBy(x=>x.Id).ToArray(),declarations,decisions);
        await tx.CommitAsync(ct);
        return details;
    }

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
