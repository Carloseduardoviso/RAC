namespace RAC.Api.Security;

/// <summary>
/// Explicit least-privilege capability matrix for the three leadership agents.
/// Capabilities are advisory authorization claims, never financial permissions.
/// </summary>
public static class RacAgentCompetencies
{
    public const string Coordination = "coordination";
    public const string Research = "research";
    public const string Risk = "risk";
    public const string CollectiveReview = "collective.review";
    public const string IndividualMemoryRead = "memory.individual.read";
    public const string EvidenceInspect = "evidence.inspect";
    public const string BibliographyInspect = "bibliography.inspect";
    public const string ScientificAssessment = "scientific.assessment.record";
    public const string RiskAssessment = "risk.assessment";
    public const string OrganizationLifecycleReview = "organization.lifecycle.review";

    private static readonly IReadOnlyDictionary<(string Id, string Role), string[]> Matrix =
        new Dictionary<(string, string), string[]>
        {
            [("ana", "COORDINATION")] =
            [
                Coordination, CollectiveReview, IndividualMemoryRead,
                ScientificAssessment, OrganizationLifecycleReview
            ],
            [("rebeca", "RESEARCH")] =
            [
                Research, CollectiveReview, IndividualMemoryRead,
                EvidenceInspect, BibliographyInspect, ScientificAssessment
            ],
            [("carlos", "RISK")] =
            [
                Risk, CollectiveReview, IndividualMemoryRead,
                EvidenceInspect, ScientificAssessment, RiskAssessment
            ]
        };

    public static IReadOnlyList<string> For(string? agentId, string? role)
        => agentId is not null && role is not null &&
           Matrix.TryGetValue((agentId, role), out var capabilities)
            ? Array.AsReadOnly(capabilities)
            : Array.Empty<string>();

    public static bool Has(string? agentId, string? role, string capability)
        => For(agentId, role).Contains(capability, StringComparer.Ordinal);
}
