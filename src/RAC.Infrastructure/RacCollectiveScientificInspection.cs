using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Diagnostic of a captured bibliographic record. No approval or persistence.
internal sealed class RacCollectiveScientificInspection(
    IDbContextFactory<RacDbContext> factory,RacCrossrefDoiReader reader)
{
    // Explicit diagnostic entry point; owns the anonymous HTTP client.
    internal static async Task<Inspection> InspectPublicAsync(
        IDbContextFactory<RacDbContext> factory,Guid memoryId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var http=RacResearchHttpTransport.CreateClient();
        return await new RacCollectiveScientificInspection(factory,new RacCrossrefDoiReader(http))
            .InspectAsync(memoryId,ct);
    }

    internal sealed record Inspection(Guid MemoryId,long? KnowledgeId,string? Doi,
        string BibliographicStatus,RacCollectiveEvidenceClassification.Classification Classification);

    internal async Task<Inspection> InspectAsync(Guid memoryId,CancellationToken ct,string? expectedFingerprint=null)
    {
        ct.ThrowIfCancellationRequested();
        ResearchKnowledgeRecord? knowledge=null;
        bool exists=false;
        if(memoryId!=Guid.Empty)
        {
            await using var db=await factory.CreateDbContextAsync(ct);
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
            if(memory?.KnowledgeId is long id && memory.ExecutionId is null)
            {
                knowledge=await db.ResearchKnowledge.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct);
                exists=knowledge is not null;
                if(expectedFingerprint is not null && (knowledge is null || RacCollectiveReviewBinding.Fingerprint(memory,knowledge)!=expectedFingerprint))
                    return new(memoryId,null,null,"SOURCE_MISSING",RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false)));
            }
            else
                exists=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct) is not null;
            await tx.CommitAsync(ct);
        }
        var status=exists?"NOT_APPLICABLE":"SOURCE_MISSING";
        if(knowledge is not null)
        {
            if(knowledge.EvidenceLevel!="TITLE_MENTION" || knowledge.ExtractorVersion!="1")
                status="UNSUPPORTED_EVIDENCE";
            else
                status=RacCollectiveScientificEvidence.Inspect(knowledge,await reader.ReadAsync(knowledge.Doi,ct));
        }
        ct.ThrowIfCancellationRequested();
        // A reproduced title mention must never set scientific validation to true.
        return new(memoryId,knowledge?.Id,knowledge?.Doi,status,
            RacCollectiveEvidenceClassification.Describe(new(exists,false,false,false,false)));
    }
}
