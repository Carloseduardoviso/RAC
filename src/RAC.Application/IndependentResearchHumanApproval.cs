using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

// Advisory evidence only; never grants execution or allocation permissions.
public static class IndependentResearchHumanApproval
{
    public sealed record Evidence(Guid ApprovalId,string Reviewer,string CohortDigest,DateTimeOffset IssuedUtc);
    public sealed record Receipt(Guid ApprovalId,string CohortDigest)
    {
        public bool TradingAuthorized=>false;
    }
    public static string Digest(string cohortId,IReadOnlyList<IndependentResearchGate.Evidence> rows)
    {
        if(string.IsNullOrWhiteSpace(cohortId))throw new ArgumentException("Cohort identity required.");
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {Schema="RAC_RESEARCH_REVIEW_V1",CohortId=cohortId,Rows=rows.OrderBy(x=>x.Month).ThenBy(x=>x.Cost).ToArray()})));
    }
    public static Receipt Validate(Evidence approval,string authenticatedReviewer,bool authorized,string cohortId,IReadOnlyList<IndependentResearchGate.Evidence> rows,DateTimeOffset now,IndependentResearchWindow? window=null)
    {
        if(!authorized || string.IsNullOrWhiteSpace(authenticatedReviewer) || approval.Reviewer!=authenticatedReviewer || approval.ApprovalId==Guid.Empty || approval.IssuedUtc>now || now-approval.IssuedUtc>TimeSpan.FromMinutes(5) || approval.CohortDigest!=Digest(cohortId,rows) || !IndependentResearchRecommendations.Evaluate(rows,approval.IssuedUtc,window).Actions.Contains("REQUEST_ANA_HUMAN_REVIEW"))
            throw new InvalidOperationException("Invalid advisory research approval.");
        return new(approval.ApprovalId,approval.CohortDigest);
    }
}
