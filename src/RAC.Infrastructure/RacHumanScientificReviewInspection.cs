using Microsoft.EntityFrameworkCore;
using RAC.Application;
using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Infrastructure;

// Read-only preparation. Bind the packet to exact audit rows, not just their statuses.
public sealed class RacHumanScientificReviewInspection(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacHumanScientificReviewPacket.Packet?> PrepareAsync(Guid memoryId,string agentId,string evidenceId,CancellationToken ct)
    {
        var resolver=new RacCollectiveReviewBinding(factory);
        var before=await resolver.ResolveAsync(memoryId,agentId,evidenceId,ct);
        if(before is null) return null;
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var packet=await PrepareWithinTransactionAsync(db,memoryId,evidenceId,before.ContentSha256,ct);
        await tx.CommitAsync(ct);
        var after=await resolver.ResolveAsync(memoryId,agentId,evidenceId,ct);
        return before==after ? packet : null;
    }
    internal static async Task<RacHumanScientificReviewPacket.Packet> PrepareWithinTransactionAsync(RacDbContext db,Guid memoryId,string evidenceId,string sourceHash,CancellationToken ct)
    {
        var assessments=await db.ScientificAssessments.AsNoTracking()
            .Where(x=>x.MemoryId==memoryId && x.EvidenceId==evidenceId && x.SourceSha256==sourceHash)
            .GroupBy(x=>x.ReviewerId).Select(g=>g.OrderByDescending(x=>x.RecordedUtc).ThenByDescending(x=>x.Id).First()).ToListAsync(ct);
        var declarations=await db.IndependentReviewerDeclarations.AsNoTracking()
            .Where(x=>x.MemoryId==memoryId && x.EvidenceId==evidenceId && x.SourceSha256==sourceHash).ToListAsync(ct);
        var consensus=RacScientificReviewConsensus.Inspect(sourceHash,assessments.Select(x=>new RacScientificReviewConsensus.Review(x.ReviewerId,x.SourceSha256,x.AssessmentStatus)));
        var packet=RacHumanScientificReviewPacket.Prepare(memoryId,sourceHash,consensus,declarations.Select(x=>new RacHumanScientificReviewPacket.Declaration(x.Id,x.SourceSha256,x.ScreeningStatus)).ToArray());
        if(packet.Digest is null) return packet;
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {Schema="RAC_HUMAN_REVIEW_AUDIT_V1",Packet=packet.Digest,Assessments=assessments.OrderBy(x=>x.Id).ToArray(),Declarations=declarations.OrderBy(x=>x.Id).ToArray()})));
        return packet with {Digest=digest};
    }
}
