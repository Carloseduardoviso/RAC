namespace RAC.Application;

// Documentary consensus is not independent scientific validation.
public static class RacScientificReviewConsensus
{
    public sealed record Review(string ReviewerId,string SourceSha256,string Status);
    public sealed record Result(string State,string[] MissingReviewers,string[] IncompleteReviewers,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public static Result Inspect(string currentHash,IEnumerable<Review> latestReviews)
    {
        string[] required=["ana","rebeca","carlos"];
        var rows=latestReviews.ToArray();
        var missing=required.Where(id=>!rows.Any(r=>r.ReviewerId==id && r.SourceSha256==currentHash)).ToArray();
        var incomplete=required.Where(id=>rows.Count(r=>r.ReviewerId==id && r.SourceSha256==currentHash)==1 &&
            rows.Any(r=>r.ReviewerId==id && r.SourceSha256==currentHash && r.Status!="DOCUMENTED_UNVERIFIED")).ToArray();
        var ambiguous=required.Any(id=>rows.Count(r=>r.ReviewerId==id && r.SourceSha256==currentHash)>1);
        return new(ambiguous?"AMBIGUOUS":missing.Length>0?"PENDING_REVIEWERS":incomplete.Length>0?"INCOMPLETE":"DOCUMENTED_CONSENSUS_UNVERIFIED",missing,incomplete,false,false,false);
    }
}
