using RAC.Application;

namespace RAC.Infrastructure;

// A recorded review state is never proof of authenticated actor identity.
internal sealed class RacCollectiveMemoryAuthorizationInspection(IRacCollectiveMemoryAuditQuery audit)
{
    internal sealed record Result(Guid MemoryId,string RecordedState,string AuthorizationStatus,
        string[] RecordedReviewers,bool EligibleForResearchSharing,bool TradingAuthorized);

    internal async Task<Result?> InspectAsync(Guid memoryId,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ct.ThrowIfCancellationRequested();
        if(memoryId==Guid.Empty) return null;
        var snapshot=await audit.ReadAsync(memoryId,ct);
        if(snapshot is null) return null;

        var reviewers=snapshot.History.Reviews.Select(r=>r.ReviewerId).ToArray();
        // No authenticated reviewer evidence is available at this boundary.
        // Never derive permission from the persisted REVIEW_COMPLETE state.
        return new(memoryId,snapshot.History.RecordedState,"AUTHENTICATED_EVIDENCE_REQUIRED",
            reviewers,false,false);
    }
}
