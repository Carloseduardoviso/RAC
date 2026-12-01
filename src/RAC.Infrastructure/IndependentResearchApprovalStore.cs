using Microsoft.EntityFrameworkCore;
using RAC.Application;
namespace RAC.Infrastructure;

// Isolated rehearsal only; never authorizes trading or changes capital.
public static class IndependentResearchApprovalStore
{
    public static async Task<IndependentResearchHumanApproval.Receipt> ConsumeAuditedAsync(RacDbContext db,IndependentResearchHumanApproval.Evidence approval,string reviewer,bool authorized,ResearchExperimentPlan.Row stress,string manifestId,TimeProvider clock,CancellationToken ct=default,IndependentResearchWindow? window=null)
    {
        RequireIsolatedTransaction(db);
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(db.Database.GetDbConnection().ConnectionString).Options;
        var factory=new IsolatedFactory(options);
        var reader=new IndependentResearchReviewReader(factory,new IndependentResearchFreezeStore(factory,clock,window),clock);
        var audited=await reader.ReadAuditedAsync(stress,manifestId,ct);
        return await ConsumeAsync(db,approval,reviewer,authorized,audited.Cohort,audited.Evidence,clock.GetUtcNow(),ct,window);
    }
    private sealed class IsolatedFactory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private static void RequireIsolatedTransaction(RacDbContext db)
    {
        var connection=db.Database.GetDbConnection();
        if(!connection.Database.StartsWith("RAC_RESEARCH_APPROVAL_TEST_",StringComparison.Ordinal) || !connection.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase) || db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Isolated transaction required.");
    }

    public static async Task<IndependentResearchHumanApproval.Receipt> ConsumeAsync(RacDbContext db,IndependentResearchHumanApproval.Evidence approval,string reviewer,bool authorized,string cohort,IReadOnlyList<IndependentResearchGate.Evidence> rows,DateTimeOffset now,CancellationToken ct=default,IndependentResearchWindow? window=null)
    {
        var connection=db.Database.GetDbConnection();
        if(!connection.Database.StartsWith("RAC_RESEARCH_APPROVAL_TEST_",StringComparison.Ordinal) || !connection.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase) || db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Isolated transaction required.");
        var receipt=IndependentResearchHumanApproval.Validate(approval,reviewer,authorized,cohort,rows,now,window);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO rac.ResearchApprovalUses (ApprovalId,Reviewer,CohortDigest,ConsumedUtc) VALUES ({receipt.ApprovalId},{reviewer},{receipt.CohortDigest},{now})",ct);
        return receipt;
    }
}
