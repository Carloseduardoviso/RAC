using Microsoft.EntityFrameworkCore;
namespace RAC.Infrastructure;

// A source binding is diagnostic only; it is not proof of independent validation.
public sealed class RacCollectiveReviewBinding(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Binding(Guid MemoryId,string ReviewerId,string SourceType,string EvidenceId);
    public async Task<Binding?> ResolveAsync(Guid memoryId,string reviewerId,string evidenceId,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==reviewerId,ct);
        if(member is null || member.Id!=reviewerId || member.State!="ACTIVE" ||
            (member.Id,member.Role) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            throw new UnauthorizedAccessException();
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        Binding? binding=null;
        if(origin is not null && memory is not null)
        {
            var expected=memory.ExecutionId is string execution && memory.KnowledgeId is null ? "execution:"+execution :
                memory.KnowledgeId is long knowledge && memory.ExecutionId is null ? "knowledge:"+knowledge.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            if(expected is not null && string.Equals(expected,evidenceId,StringComparison.Ordinal))
                binding=new(memoryId,reviewerId,origin.SourceType,expected);
        }
        await tx.CommitAsync(ct);
        return binding;
    }
    public async Task<RAC.Application.RacCollectiveEvidenceClassification.Classification> InspectBoundSourceAsync(Guid memoryId,string reviewerId,string evidenceId,CancellationToken ct)
    {
        var binding=await ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        if(binding is null)
            return RAC.Application.RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false));
        var inspection=await new RacCollectiveEvidenceInspection(factory).InspectAsync(memoryId,ct);
        // Local diagnostics cannot establish independent scientific validity.
        return inspection.Classification;
    }
    internal async Task<RAC.Application.RacCollectiveEvidenceClassification.Classification> InspectBoundReplayAsync(Guid memoryId,string reviewerId,string evidenceId,RacCollectivePublicReplay replay,CancellationToken ct)
    {
        var before=await ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        if(before is null)
            return RAC.Application.RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false));
        if(before.SourceType!="QUANTITATIVE_EXECUTION")
            return RAC.Application.RacCollectiveEvidenceClassification.Describe(new(true,false,false,false,false));
        var result=await new RacCollectiveEvidenceReplayInspection(factory,replay).InspectAsync(memoryId,ct);
        var after=await ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        return before==after ? result : RAC.Application.RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false));
    }
    // Explicit diagnostic only; no approval, persistence or trading authorization.
    public async Task<RAC.Application.RacCollectiveEvidenceClassification.Classification> InspectBoundPublicReplayAsync(Guid memoryId,string reviewerId,string evidenceId,CancellationToken ct)
    {
        using var http=RacResearchHttpTransport.CreateClient();
        return await InspectBoundReplayAsync(memoryId,reviewerId,evidenceId,new RacCollectivePublicReplay(new GabrielPublicArchiveClient(http)),ct);
    }
}
