using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Api;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacImprovementDecisionAuditTests
{
    private static RacDbContext Context() => new(new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_Audit_Model_Only;Integrated Security=True;TrustServerCertificate=True")
        .Options);

    [Fact]
    public void Decision_model_has_unique_review_per_proposal_version()
    {
        using var db = Context();
        var entity = db.Model.FindEntityType(typeof(RacImprovementDecisionRecord))!;
        Assert.Equal("ImprovementDecisions", entity.GetTableName());
        Assert.Equal("rac", entity.GetSchema());
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(p => p.Name).SequenceEqual(
                new[] { "ProposalId", "ProposalDigest", "ReviewerId" }));
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task Change_tracker_rejects_changes_before_database_access(EntityState state)
    {
        using var db = Context();
        db.Entry(new RacImprovementDecisionRecord { Id = Guid.NewGuid() }).State = state;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Migration_protects_audit_against_direct_update_and_delete()
    {
        using var db = Context();
        var migration = db.Database.GetMigrations().Single(x => x.EndsWith("_ImprovementDecisionAudit"));
        var prior = db.Database.GetMigrations().TakeWhile(x => x != migration).Last();
        var script = db.GetService<IMigrator>().GenerateScript(prior, migration);
        Assert.Contains("TR_ImprovementDecisions_AppendOnly", script);
        Assert.Contains("INSTEAD OF UPDATE, DELETE", script);
        Assert.Contains("CREATE UNIQUE INDEX", script);
    }

    [Fact]
    public void Documentary_digest_changes_with_reviewed_content()
    {
        var proposal = new RacImprovementDashboard.Proposal("MEL-000001", "Proposta", "SOLICITACAO",
            "TRIAGEM", "44.09", "", "2026-12-17T00:00:00Z", "P1", "VINCULO_VALIDO",
            "AVALIADA", "PENDENTE", [], true, false);
        var digest = RacImprovementDecisionStore.Fingerprint(proposal);
        Assert.Equal(64, digest.Length);
        Assert.Equal(digest, RacImprovementDecisionStore.Fingerprint(proposal));
        Assert.NotEqual(digest, RacImprovementDecisionStore.Fingerprint(proposal with { titulo = "Alterada" }));
        Assert.NotEqual(digest, RacImprovementDecisionStore.Fingerprint(proposal with { status = "REJEITADA" }));
    }
}
