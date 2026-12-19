namespace RAC.Application;

// Pure review policy. Declared reviewer identities are not authentication.
public static class RacCollectiveMemoryReview
{
    public sealed record Review(Guid MemoryId,string ReviewerId,string EvidenceId,bool Approved);
    public sealed record Decision(string State,bool EligibleForResearchSharing,bool TradingAuthorized);

    public static Decision Evaluate(Guid memoryId,IEnumerable<Review> reviews)
    {
        if(memoryId==Guid.Empty) throw new ArgumentException("Invalid memory identity.");
        ArgumentNullException.ThrowIfNull(reviews);
        var rows=reviews.ToArray();
        if(rows.Any(x=>x is null || x.MemoryId!=memoryId ||
            x.ReviewerId is not ("ana" or "rebeca" or "carlos") ||
            string.IsNullOrWhiteSpace(x.EvidenceId)||x.EvidenceId.Length>128||x.EvidenceId.Any(char.IsControl)) ||
            rows.GroupBy(x=>x.ReviewerId,StringComparer.Ordinal).Any(g=>g.Count()>1) ||
            rows.GroupBy(x=>x.EvidenceId.Trim(),StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))
            return new("INVALID_REVIEW",false,false);
        if(rows.Any(x=>!x.Approved)) return new("REJECTED",false,false);
        if(rows.Length!=3) return new("PENDING_REVIEW",false,false);
        return new("REVIEW_COMPLETE",true,false);
    }
}
