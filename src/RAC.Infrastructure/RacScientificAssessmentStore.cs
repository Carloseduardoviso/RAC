using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

// Persists an authenticated, source-bound assessment as audit evidence only.
public sealed class RacScientificAssessmentStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Recorded(Guid Id, Guid MemoryId, string ReviewerId, string EvidenceId,
        string SourceSha256, string AssessmentStatus, DateTimeOffset RecordedUtc,
        bool ScientificValidated, bool SharingAuthorized, bool TradingAuthorized);

    public async Task<IReadOnlyList<Recorded>> ReadAsync(Guid memoryId,string reviewerId,int limit,CancellationToken ct)
    {
        if(memoryId==Guid.Empty || limit is < 1 or > 500) throw new ArgumentException("Invalid audit query.");
        await using var db=await factory.CreateDbContextAsync(ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==reviewerId,ct);
        var role=reviewerId switch { "ana"=>"COORDINATION", "rebeca"=>"RESEARCH", "carlos"=>"RISK", _=>"" };
        if(member is null || member.State!="ACTIVE" || member.Role!=role)
            throw new UnauthorizedAccessException("Active authenticated leadership membership is required.");
        return await db.ScientificAssessments.AsNoTracking()
            .Where(x=>x.MemoryId==memoryId)
            .OrderByDescending(x=>x.RecordedUtc).ThenByDescending(x=>x.Id)
            .Take(limit)
            .Select(x=>new Recorded(x.Id,x.MemoryId,x.ReviewerId,x.EvidenceId,x.SourceSha256,
                x.AssessmentStatus,x.RecordedUtc,false,false,false))
            .ToListAsync(ct);
    }
    public async Task<RAC.Application.RacScientificReviewConsensus.Result?> InspectConsensusAsync(Guid memoryId,string reviewerId,string evidenceId,CancellationToken ct)
    {
        var resolver=new RacCollectiveReviewBinding(factory);
        var before=await resolver.ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        if(before is null) return null;
        await using var db=await factory.CreateDbContextAsync(ct);
        var rows=await db.ScientificAssessments.AsNoTracking()
            .Where(x=>x.MemoryId==memoryId && x.EvidenceId==evidenceId && x.SourceSha256==before.ContentSha256)
            .GroupBy(x=>x.ReviewerId)
            .Select(g=>g.OrderByDescending(x=>x.RecordedUtc).ThenByDescending(x=>x.Id).First())
            .ToListAsync(ct);
        var after=await resolver.ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        if(before!=after) return null;
        return RAC.Application.RacScientificReviewConsensus.Inspect(before.ContentSha256,
            rows.Select(x=>new RAC.Application.RacScientificReviewConsensus.Review(x.ReviewerId,x.SourceSha256,x.AssessmentStatus)));
    }
    public async Task<Recorded> RecordAsync(RacCollectiveReviewBinding.Binding expected,
        RAC.Application.RacScientificReviewChecklist.Assessment assessment, string assessmentStatus,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(assessment);
        if (assessmentStatus is not ("INCOMPLETE" or "DOCUMENTED_UNVERIFIED"))
            throw new ArgumentException("Invalid audit assessment status.", nameof(assessmentStatus));
        if (expected.MemoryId == Guid.Empty || string.IsNullOrWhiteSpace(expected.ReviewerId) ||
            string.IsNullOrWhiteSpace(expected.EvidenceId) || expected.ContentSha256.Length != 64)
            throw new ArgumentException("Invalid evidence binding.", nameof(expected));

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var member = await db.OrganizationMembers.SingleOrDefaultAsync(x => x.Id == expected.ReviewerId, ct);
        var role = expected.ReviewerId switch { "ana" => "COORDINATION", "rebeca" => "RESEARCH", "carlos" => "RISK", _ => "" };
        if (member is null || member.State != "ACTIVE" || member.Role != role)
            throw new UnauthorizedAccessException("Active authenticated leadership membership is required.");

        var memory = await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x => x.Id == expected.MemoryId, ct);
        var origin = await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db, memory, ct);
        if (memory is null || origin is null)
            throw new InvalidOperationException("Collective memory source is not bound.");
        var canonical = memory.KnowledgeId is long knowledge && memory.ExecutionId is null
            ? "knowledge:" + knowledge.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : memory.ExecutionId is string execution && memory.KnowledgeId is null ? "execution:" + execution : null;
        if (canonical is null || !string.Equals(canonical, expected.EvidenceId, StringComparison.Ordinal))
            throw new InvalidOperationException("Evidence reference does not match the collective memory.");

        object? source = memory.KnowledgeId is long kid
            ? await db.ResearchKnowledge.AsNoTracking().SingleOrDefaultAsync(x => x.Id == kid, ct)
            : await db.ResearchQuantitativeExecutions.AsNoTracking().SingleOrDefaultAsync(x => x.ExecutionId == memory.ExecutionId, ct);
        if (source is null || !string.Equals(RacCollectiveReviewBinding.Fingerprint(memory, source), expected.ContentSha256, StringComparison.Ordinal))
            throw new InvalidOperationException("Evidence changed after assessment.");

        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.ScientificAssessments.Add(new RacScientificAssessmentRecord
        {
            Id = id, MemoryId = expected.MemoryId, ReviewerId = expected.ReviewerId,
            EvidenceId = expected.EvidenceId, SourceSha256 = expected.ContentSha256,
            AssessmentJson = System.Text.Json.JsonSerializer.Serialize(assessment),
            AssessmentStatus = assessmentStatus, RecordedUtc = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(id, expected.MemoryId, expected.ReviewerId, expected.EvidenceId,
            expected.ContentSha256, assessmentStatus, now, false, false, false);
    }
}
