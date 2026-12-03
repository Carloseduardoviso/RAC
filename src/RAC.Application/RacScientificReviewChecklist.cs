namespace RAC.Application;

// Completeness of a submitted assessment is not proof of scientific validity.
public static class RacScientificReviewChecklist
{
    public sealed record Assessment(string? Hypothesis,string? Methodology,string? DatasetReference,
        string? Results,string? Limitations,string? IndependentReplicationReference,string? RacApplicability);
    public sealed record Result(string Status,string[] MissingCriteria,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public static Result Inspect(Assessment assessment)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        var fields=new (string Name,string? Value)[]
        {
            ("HYPOTHESIS",assessment.Hypothesis),("METHODOLOGY",assessment.Methodology),
            ("DATASET_REFERENCE",assessment.DatasetReference),("RESULTS",assessment.Results),
            ("LIMITATIONS",assessment.Limitations),("INDEPENDENT_REPLICATION_REFERENCE",assessment.IndependentReplicationReference),
            ("RAC_APPLICABILITY",assessment.RacApplicability)
        };
        var missing=fields.Where(x=>string.IsNullOrWhiteSpace(x.Value) || x.Value.Length>4000 || x.Value.Any(c=>char.IsControl(c) && c!='\n' && c!='\r' && c!='\t')).Select(x=>x.Name).ToArray();
        return new(missing.Length==0?"DOCUMENTED_UNVERIFIED":"INCOMPLETE",missing,false,false,false);
    }
}
