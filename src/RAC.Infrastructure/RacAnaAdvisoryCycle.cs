using RAC.Application;

namespace RAC.Infrastructure;

// Advisory-only composition. A failed write fails the cycle rather than reporting success.
public sealed class RacAnaAdvisoryCycle(RacAnaRecentReview review, RacAnaAdvisoryStore store, RacAnaReviewRequestStore? requests = null, CarlosReviewRequestBatch? financial = null, RacAnaPersistedCapitalReview? capital = null)
{
    public async Task<RacAnaAdvisoryResult> RunAsync(DateTimeOffset now, TimeSpan maxAge, CancellationToken ct)
    {
        if(financial is not null) await financial.RunAsync(now,maxAge,ct);
        var result = await review.ReviewAsync(now,maxAge,ct);
        if(capital is not null) result = await capital.ReviewAsync(result,now,maxAge,ct);
        await store.SaveAsync(result,now,ct);
        if(requests is not null && result.EvidenceIds.Count>0) await requests.SaveIndependentAsync(result,now,ct);
        return result;
    }
}
