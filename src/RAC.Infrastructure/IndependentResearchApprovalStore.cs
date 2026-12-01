using Microsoft.EntityFrameworkCore;
using RAC.Application;
namespace RAC.Infrastructure;

// Isolated rehearsal only; never authorizes trading or changes capital.
public static class IndependentResearchApprovalStore
{
    public static async Task<IndependentResearchHumanApproval.Receipt> ConsumeAsync(RacDbContext db,IndependentResearchHumanApproval.Evidence approval,string reviewer,bool authorized,string cohort,IReadOnlyList<IndependentResearchGate.Evidence> rows,DateTimeOffset now,CancellationToken ct=default)
    {
        var connection=db.Database.GetDbConnection();
        if(!connection.Database.StartsWith("RAC_RESEARCH_APPROVAL_TEST_",StringComparison.Ordinal) || !connection.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase) || db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Isolated transaction required.");
        var receipt=IndependentResearchHumanApproval.Validate(approval,reviewer,authorized,cohort,rows,now);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO rac.ResearchApprovalUses (ApprovalId,Reviewer,CohortDigest,ConsumedUtc) VALUES ({receipt.ApprovalId},{reviewer},{receipt.CohortDigest},{now})",ct);
        return receipt;
    }
}
