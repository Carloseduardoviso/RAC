using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Text.Json;
namespace RAC.Infrastructure;

// Records a declaration submitted by leadership, not an authenticated external reviewer.
public sealed class RacIndependentReviewerDeclarationStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Receipt(Guid Id,string State,string[] Reasons,bool IndependenceVerified,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public sealed record HistoryItem(Guid Id,string SubmittedBy,string EvidenceId,string SourceSha256,string State,string[] Reasons,DateTimeOffset RecordedUtc,bool IndependenceVerified,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public async Task<IReadOnlyList<HistoryItem>> ReadAsync(Guid memoryId,string agentId,int limit,CancellationToken ct)
    {
        if(memoryId==Guid.Empty || limit is <1 or >500) throw new ArgumentException("Invalid history query.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==agentId,ct);
        if(member is null || member.Id!=agentId || member.State!="ACTIVE" ||
            (member.Id,member.Role) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK"))) throw new UnauthorizedAccessException();
        var rows=await db.IndependentReviewerDeclarations.AsNoTracking().Where(x=>x.MemoryId==memoryId)
            .OrderByDescending(x=>x.RecordedUtc).ThenByDescending(x=>x.Id).Take(limit)
            .Select(x=>new {x.Id,x.SubmittedBy,x.EvidenceId,x.SourceSha256,x.ScreeningStatus,x.ReasonsJson,x.RecordedUtc}).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return rows.Select(x=>new HistoryItem(x.Id,x.SubmittedBy,x.EvidenceId,x.SourceSha256,x.ScreeningStatus,
            JsonSerializer.Deserialize<string[]>(x.ReasonsJson)??[],x.RecordedUtc,false,false,false,false)).ToArray();
    }
    public async Task<Receipt> RecordAsync(RacCollectiveReviewBinding.Binding expected,RacIndependentReviewerScreening.Declaration declaration,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(declaration);
        var json=JsonSerializer.Serialize(declaration);
        if(json.Length>8000) throw new ArgumentException("Declaration too large.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==expected.ReviewerId,ct);
        if(member is null || member.Id!=expected.ReviewerId || member.State!="ACTIVE" ||
            (member.Id,member.Role) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK"))) throw new UnauthorizedAccessException();
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==expected.MemoryId,ct);
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        if(memory is null || origin is null || origin.SourceType!=expected.SourceType) throw new InvalidOperationException("Source not bound.");
        var canonical=memory.KnowledgeId is long kid?"knowledge:"+kid.ToString(System.Globalization.CultureInfo.InvariantCulture):"execution:"+memory.ExecutionId;
        object? source=memory.KnowledgeId is long knowledgeId
            ? await db.ResearchKnowledge.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==knowledgeId,ct)
            : await db.ResearchQuantitativeExecutions.AsNoTracking().SingleOrDefaultAsync(x=>x.ExecutionId==memory.ExecutionId,ct);
        if(source is null || canonical!=expected.EvidenceId || RacCollectiveReviewBinding.Fingerprint(memory,source)!=expected.ContentSha256) throw new InvalidOperationException("Source changed.");
        var members=await db.OrganizationMembers.AsNoTracking().Select(x=>x.Id).ToListAsync(ct);
        var result=RacIndependentReviewerScreening.Inspect(declaration,expected.ContentSha256,members);
        var id=Guid.NewGuid();
        db.IndependentReviewerDeclarations.Add(new RacIndependentReviewerDeclarationRecord
        {
            Id=id,MemoryId=expected.MemoryId,SubmittedBy=member.Id,EvidenceId=canonical,SourceSha256=expected.ContentSha256,
            DeclarationJson=json,ScreeningStatus=result.State,ReasonsJson=JsonSerializer.Serialize(result.Reasons),RecordedUtc=DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(id,result.State,result.Reasons,false,false,false,false);
    }
}
