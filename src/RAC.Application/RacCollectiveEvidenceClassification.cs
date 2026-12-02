namespace RAC.Application;

// Describes reported observations, not authenticated evidence or permissions.
public static class RacCollectiveEvidenceClassification
{
    public sealed record Observation(bool SourceExists,bool IntegrityVerified,
        bool ExperimentReproduced,bool ScientificEvidenceValidated,bool ReviewAuthenticated);
    public sealed record Classification(string SourceStatus,string IntegrityStatus,
        string ReplayStatus,string ScientificStatus,string ReviewStatus,
        bool SharingAuthorized,bool TradingAuthorized);

    public static Classification Describe(Observation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if(!observation.SourceExists)
            return new("SOURCE_MISSING","NOT_ESTABLISHED","NOT_ESTABLISHED",
                "NOT_ESTABLISHED","NOT_ESTABLISHED",false,false);

        return new("SOURCE_EXISTS",
            observation.IntegrityVerified?"REPORTED_VERIFIED":"NOT_ESTABLISHED",
            observation.IntegrityVerified && observation.ExperimentReproduced
                ?"REPORTED_REPRODUCED":"NOT_ESTABLISHED",
            observation.ScientificEvidenceValidated?"REPORTED_VALIDATED":"NOT_ESTABLISHED",
            observation.ReviewAuthenticated?"REPORTED_AUTHENTICATED":"NOT_ESTABLISHED",
            false,false);
    }
}
