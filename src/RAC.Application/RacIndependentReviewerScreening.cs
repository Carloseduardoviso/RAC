namespace RAC.Application;

// Declarations are screening inputs, not proof of reviewer identity or independence.
public static class RacIndependentReviewerScreening
{
    public sealed record Declaration(string ReviewerId,string SourceSha256,string Affiliation,string ReplicationReference,bool? AuthoredSource,bool? FinancialConflict,bool? SupervisoryConflict);
    public sealed record Result(string State,string[] Reasons,bool IndependenceVerified,bool ScientificValidated,bool SharingAuthorized,bool TradingAuthorized);
    public static Result Inspect(Declaration declaration,string currentHash,IReadOnlyCollection<string> internalReviewerIds)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        var reasons=new List<string>();
        bool Valid(string? s,int max)=>!string.IsNullOrWhiteSpace(s) && s.Length<=max && !s.Any(char.IsControl);
        if(!Valid(currentHash,64) || currentHash.Length!=64 || !currentHash.All(Uri.IsHexDigit) || !string.Equals(currentHash,declaration.SourceSha256,StringComparison.Ordinal)) reasons.Add("SOURCE_NOT_BOUND");
        if(!Valid(declaration.ReviewerId,128) || internalReviewerIds.Any(id=>string.Equals(id.Trim(),declaration.ReviewerId?.Trim(),StringComparison.OrdinalIgnoreCase))) reasons.Add("REVIEWER_NOT_INDEPENDENT");
        if(!Valid(declaration.Affiliation,400) || !Valid(declaration.ReplicationReference,1000)) reasons.Add("DOCUMENTATION_MISSING");
        if(declaration.AuthoredSource!=false || declaration.FinancialConflict!=false || declaration.SupervisoryConflict!=false) reasons.Add("CONFLICT_OR_UNDECLARED");
        return new(reasons.Count==0?"DECLARED_UNVERIFIED":"SCREENING_BLOCKED",reasons.ToArray(),false,false,false,false);
    }
}
