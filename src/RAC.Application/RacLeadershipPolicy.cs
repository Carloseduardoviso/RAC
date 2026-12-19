namespace RAC.Application;

// Advisory only: never changes membership or authorizes execution.
public static class RacLeadershipPolicy
{
    public sealed record Evidence(int Competence, int Quality, int Risk, int CostEfficiency, bool Compliant);
    public static string Evaluate(string memberId, bool essential, Evidence evidence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        ArgumentNullException.ThrowIfNull(evidence);
        if (new[] { evidence.Competence, evidence.Quality, evidence.Risk, evidence.CostEfficiency }.Any(x => x < 0 || x > 100))
            throw new ArgumentOutOfRangeException(nameof(evidence));
        if (essential || RacOrganization.Leaders.Any(x => string.Equals(x.Id, memberId.Trim(), StringComparison.OrdinalIgnoreCase)))
            return "ESSENTIAL_REVIEW_REQUIRED";
        if (!evidence.Compliant || evidence.Risk >= 80) return "DEACTIVATION_REVIEW";
        if (evidence.Competence < 40 || evidence.Quality < 40) return "REPLACEMENT_REVIEW";
        if (evidence.Competence < 60 || evidence.Quality < 60 || evidence.CostEfficiency < 50 || evidence.Risk > 40)
            return "DEMOTION_REVIEW";
        if (evidence.Competence >= 85 && evidence.Quality >= 85 && evidence.CostEfficiency >= 75 && evidence.Risk <= 20)
            return "PROMOTION_REVIEW";
        return "RETAIN_REVIEW";
    }
}
