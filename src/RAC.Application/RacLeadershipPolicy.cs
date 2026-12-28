namespace RAC.Application;

// Advisory only: never changes membership or authorizes execution.
public static class RacLeadershipPolicy
{
    public sealed record Evidence(int Competence, int Quality, int Risk, int CostEfficiency, bool Compliant);
    public sealed record Review(string Decision, Evidence DeclaredEvidence, IReadOnlyList<string> Reasons)
    {
        public bool HumanReviewRequired => true;
        public bool IndependentEvidenceVerified => false;
        public bool MembershipChangeAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static string Evaluate(string memberId, bool essential, Evidence evidence)
        => Explain(memberId,essential,evidence).Decision;

    public static Review Explain(string memberId, bool essential, Evidence evidence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        ArgumentNullException.ThrowIfNull(evidence);
        if (new[] { evidence.Competence, evidence.Quality, evidence.Risk, evidence.CostEfficiency }.Any(x => x < 0 || x > 100))
            throw new ArgumentOutOfRangeException(nameof(evidence));

        Review Result(string decision, params string[] reasons)
            => new(decision,evidence,Array.AsReadOnly(reasons));

        if (essential || RacOrganization.Leaders.Any(x => string.Equals(x.Id, memberId.Trim(), StringComparison.OrdinalIgnoreCase)))
            return Result("ESSENTIAL_REVIEW_REQUIRED","ESSENTIAL_OR_FOUNDING_MEMBER");

        var reasons=new List<string>();
        if (!evidence.Compliant) reasons.Add("NON_COMPLIANT");
        if (evidence.Risk >= 80) reasons.Add("RISK_HIGH");
        if (reasons.Count > 0) return Result("DEACTIVATION_REVIEW",reasons.ToArray());

        if (evidence.Competence < 40) reasons.Add("COMPETENCE_CRITICAL");
        if (evidence.Quality < 40) reasons.Add("QUALITY_CRITICAL");
        if (reasons.Count > 0) return Result("REPLACEMENT_REVIEW",reasons.ToArray());

        if (evidence.Competence < 60) reasons.Add("COMPETENCE_LOW");
        if (evidence.Quality < 60) reasons.Add("QUALITY_LOW");
        if (evidence.CostEfficiency < 50) reasons.Add("COST_EFFICIENCY_LOW");
        if (evidence.Risk > 40) reasons.Add("RISK_ELEVATED");
        if (reasons.Count > 0) return Result("DEMOTION_REVIEW",reasons.ToArray());

        if (evidence.Competence >= 85 && evidence.Quality >= 85 && evidence.CostEfficiency >= 75 && evidence.Risk <= 20)
            return Result("PROMOTION_REVIEW","DECLARED_CRITERIA_MET");
        return Result("RETAIN_REVIEW","NO_OTHER_REVIEW_TRIGGER");
    }
}
