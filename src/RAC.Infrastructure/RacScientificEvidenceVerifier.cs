using RAC.Application;
namespace RAC.Infrastructure;

// Local independent diagnostics, never a scientific approval.
public sealed class RacScientificEvidenceVerifier(RacCollectiveReviewBinding binding)
{
    public sealed record Criterion(string Name,string Status);
    public sealed record Diagnostic(string State,Criterion[] Criteria,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public async Task<Diagnostic> InspectAsync(Guid memoryId,string reviewerId,string evidenceId,RacScientificReviewChecklist.Assessment assessment,CancellationToken ct)
    {
        var checklist=RacScientificReviewChecklist.Inspect(assessment);
        var source=await binding.ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        var classification=source is null ? null : await binding.InspectBoundSourceAsync(memoryId,reviewerId,evidenceId,ct);
        var after=await binding.ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        var bound=source is not null && source==after && classification?.SourceStatus=="SOURCE_EXISTS";
        return Describe(checklist,bound);
    }
    internal static Diagnostic Describe(RacScientificReviewChecklist.Result checklist,bool bound)
    {
        string[] names=["HYPOTHESIS","METHODOLOGY","DATASET_REFERENCE","RESULTS","LIMITATIONS","INDEPENDENT_REPLICATION_REFERENCE","RAC_APPLICABILITY"];
        var criteria=names.Select(n=>new Criterion(n,checklist.MissingCriteria.Contains(n)?"INCOMPLETE":"DOCUMENTED_UNVERIFIED")).Prepend(new Criterion("SOURCE_BINDING",bound?"BOUND":"NOT_BOUND")).ToArray();
        return new(!bound?"SOURCE_NOT_BOUND":checklist.Status,criteria,false,false,false);
    }
    public sealed record ReplayDiagnostic(Diagnostic Assessment,RacCollectiveEvidenceClassification.Classification Replay);
    public async Task<ReplayDiagnostic> InspectPublicReplayAsync(Guid memoryId,string reviewerId,string evidenceId,RacScientificReviewChecklist.Assessment assessment,CancellationToken ct)
    {
        return await InspectReplayCoreAsync(memoryId,reviewerId,evidenceId,assessment,null,ct);
    }
    internal async Task<ReplayDiagnostic> InspectReplayCoreAsync(Guid memoryId,string reviewerId,string evidenceId,RacScientificReviewChecklist.Assessment assessment,RacCollectivePublicReplay? transport,CancellationToken ct)
    {
        var before=await binding.ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        var diagnostic=await InspectAsync(memoryId,reviewerId,evidenceId,assessment,ct);
        var replay=RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false));
        if(before is not null && before.SourceType=="QUANTITATIVE_EXECUTION" && diagnostic.State=="DOCUMENTED_UNVERIFIED")
            replay=transport is null ? await binding.InspectBoundPublicReplayAsync(memoryId,reviewerId,evidenceId,ct) : await binding.InspectBoundReplayAsync(memoryId,reviewerId,evidenceId,transport,ct);
        var after=await binding.ResolveAsync(memoryId,reviewerId,evidenceId,ct);
        if(before!=after || after is null)
            return new(Describe(RacScientificReviewChecklist.Inspect(assessment),false),RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false)));
        return new(diagnostic,replay);
    }
}
