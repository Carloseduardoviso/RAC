using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacImprovementTransitionRequestAuditTests
{
    private static RacDbContext Context() => new(new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_Transition_Audit_Model_Only;Integrated Security=True;TrustServerCertificate=True")
        .Options);

    [Fact]
    public void Transition_request_model_is_append_only_with_unique_request_per_version()
    {
        using var db = Context();
        var entity = db.Model.FindEntityType(typeof(RacImprovementTransitionRequestRecord))!;
        Assert.Equal("ImprovementTransitionRequests", entity.GetTableName());
        Assert.Equal("rac", entity.GetSchema());
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(p => p.Name).SequenceEqual(
                new[] { "ProposalId", "ProposalDigest", "ToStatus", "RequesterId" }));
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task Change_tracker_rejects_request_mutation_before_database_access(EntityState state)
    {
        using var db = Context();
        db.Entry(new RacImprovementTransitionRequestRecord { Id = Guid.NewGuid() }).State = state;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Attestation_model_keeps_unverified_status_and_unique_actor_per_kind()
    {
        using var db = Context();
        var entity = db.Model.FindEntityType(typeof(RacImprovementTransitionAttestationRecord))!;
        Assert.Equal("ImprovementTransitionAttestations", entity.GetTableName());
        Assert.Equal("rac", entity.GetSchema());
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(p => p.Name).SequenceEqual(
                new[] { "TransitionRequestId", "Kind", "ActorId" }));
        Assert.Equal("DECLARED_UNVERIFIED", new RacImprovementTransitionAttestationRecord().VerificationStatus);
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task Attestation_changes_rejected_before_database_access(EntityState state)
    {
        using var db = Context();
        db.Entry(new RacImprovementTransitionAttestationRecord { Id = Guid.NewGuid() }).State = state;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Migration_protects_attestations_from_sql_mutation()
    {
        using var db = Context();
        var migration = db.Database.GetMigrations().Single(x =>
            x.EndsWith("_ImprovementTransitionEvidenceDeclarations"));
        var prior = db.Database.GetMigrations().TakeWhile(x => x != migration).Last();
        var script = db.GetService<IMigrator>().GenerateScript(prior, migration);
        Assert.Contains("TR_ImprovementTransitionAttestations_AppendOnly", script);
        Assert.Contains("INSTEAD OF UPDATE, DELETE", script);
        Assert.Contains("DECLARED_UNVERIFIED", script);
        Assert.Contains("CREATE UNIQUE INDEX", script);
    }

    [Fact]
    public void Migration_protects_transition_requests_from_direct_update_and_delete()
    {
        using var db = Context();
        var migration = db.Database.GetMigrations().Single(x => x.EndsWith("_ImprovementTransitionRequestAudit"));
        var prior = db.Database.GetMigrations().TakeWhile(x => x != migration).Last();
        var script = db.GetService<IMigrator>().GenerateScript(prior, migration);
        Assert.Contains("TR_ImprovementTransitionRequests_AppendOnly", script);
        Assert.Contains("INSTEAD OF UPDATE, DELETE", script);
        Assert.Contains("CREATE UNIQUE INDEX", script);
        Assert.Contains("CK_ImprovementTransitionRequests_Status", script);
    }
}
