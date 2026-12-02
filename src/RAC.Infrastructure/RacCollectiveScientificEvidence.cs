using RAC.Domain;

namespace RAC.Infrastructure;

// Re-extracts a bibliographic hint from separately supplied publication metadata.
// A matching title is not independent scientific validation or a review approval.
internal static class RacCollectiveScientificEvidence
{
    internal static string Inspect(ResearchKnowledgeRecord knowledge,
        CrossrefPublicationMetadata.Publication? publication)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        if(publication is null) return "METADATA_UNAVAILABLE";
        if(string.IsNullOrWhiteSpace(knowledge.Doi) ||
            !string.Equals(knowledge.Doi,publication.Doi,StringComparison.OrdinalIgnoreCase))
            return "DOI_MISMATCH";
        if(knowledge.EvidenceLevel!="TITLE_MENTION" || knowledge.ExtractorVersion!="1")
            return "UNSUPPORTED_EVIDENCE";
        return ResearchTitleEvidence.Extract(publication.Title).Any(h=>
            h.Category==knowledge.Category && h.Term==knowledge.Term && h.Evidence==knowledge.Evidence)
            ?"TITLE_MENTION_REPRODUCED":"TITLE_MENTION_NOT_REPRODUCED";
    }
}
