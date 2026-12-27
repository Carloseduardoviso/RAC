using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;
namespace RAC.Infrastructure;

// Isolated rehearsal only; never authorizes trading or changes capital.
public static class IndependentResearchApprovalStore
{
    private const string FixturePrefix="RAC_RESEARCH_APPROVAL_TEST_";
    private const string FixtureServer=@"(localdb)\MSSQLLocalDB";

    public static async Task<IndependentResearchHumanApproval.Receipt> ConsumeAuditedAsync(RacDbContext db,IndependentResearchHumanApproval.Evidence approval,string reviewer,bool authorized,ResearchExperimentPlan.Row stress,string manifestId,TimeProvider clock,CancellationToken ct=default,IndependentResearchWindow? window=null)
    {
        await RequireIsolatedTransactionAsync(db,ct);
        // The caller owns the serializable transaction, including historical audit,
        // evidence cohort and receipt insert. No independent context may release
        // the evidence locks before the receipt is consumed.
        var audited=await IndependentResearchReviewReader.ReadWithinTransactionAsync(db,stress,manifestId,clock,window??IndependentResearchWindow.V1,ct);
        return await ConsumeAsync(db,approval,reviewer,authorized,audited.Cohort,audited.Evidence,clock.GetUtcNow(),ct,window);
    }

    private static bool IsFixtureName(string candidate)
    {
        if(!candidate.StartsWith(FixturePrefix,StringComparison.Ordinal))return false;
        var suffix=candidate[FixturePrefix.Length..];
        return Guid.TryParseExact(suffix,"N",out var identity) && identity!=Guid.Empty &&
            suffix.Equals(identity.ToString("N"),StringComparison.Ordinal);
    }

    private static async Task RequireIsolatedTransactionAsync(RacDbContext db,CancellationToken ct)
    {
        var connection=db.Database.GetDbConnection();
        var transaction=db.Database.CurrentTransaction?.GetDbTransaction();
        SqlConnectionStringBuilder configured;
        try { configured=new SqlConnectionStringBuilder(connection.ConnectionString); }
        catch(ArgumentException) { throw new InvalidOperationException("Isolated transaction required."); }
        if(!IsFixtureName(connection.Database) ||
            !configured.InitialCatalog.Equals(connection.Database,StringComparison.Ordinal) ||
            !connection.DataSource.Equals(FixtureServer,StringComparison.OrdinalIgnoreCase) ||
            !configured.DataSource.Equals(FixtureServer,StringComparison.OrdinalIgnoreCase) ||
            !configured.IntegratedSecurity || configured.AttachDBFilename.Length!=0 ||
            configured.FailoverPartner.Length!=0 || configured.UserID.Length!=0 || configured.Password.Length!=0 ||
            transaction is null || transaction.IsolationLevel!=IsolationLevel.Serializable ||
            !ReferenceEquals(transaction.Connection,connection) || connection.State!=ConnectionState.Open ||
            connection is not SqlConnection || db.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Isolated transaction required.");

        // Check the actual SQL catalog only after all metadata and transaction
        // boundaries have been verified. No command is issued for invalid targets.
        await using var command=connection.CreateCommand();
        command.Transaction=transaction;
        command.CommandText="SELECT DB_NAME()";
        if(await command.ExecuteScalarAsync(ct) is not string actual ||
            !actual.Equals(configured.InitialCatalog,StringComparison.Ordinal))
            throw new InvalidOperationException("Isolated transaction required.");
    }

    public static async Task<IndependentResearchHumanApproval.Receipt> ConsumeAsync(RacDbContext db,IndependentResearchHumanApproval.Evidence approval,string reviewer,bool authorized,string cohort,IReadOnlyList<IndependentResearchGate.Evidence> rows,DateTimeOffset now,CancellationToken ct=default,IndependentResearchWindow? window=null)
    {
        await RequireIsolatedTransactionAsync(db,ct);
        var receipt=IndependentResearchHumanApproval.Validate(approval,reviewer,authorized,cohort,rows,now,window);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO rac.ResearchApprovalUses (ApprovalId,Reviewer,CohortDigest,ConsumedUtc) VALUES ({receipt.ApprovalId},{reviewer},{receipt.CohortDigest},{now})",ct);
        return receipt;
    }
}
