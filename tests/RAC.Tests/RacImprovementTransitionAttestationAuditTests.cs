using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacImprovementTransitionAttestationAuditTests
{
    private static RacDbContext Context() => new(new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_Attestation_Audit_Model_Only;Integrated Security=True;TrustServerCertificate=True")
        .Options);

    [Fact]
    public void Attestation_model_restricts_parent_deletion_and_requires_unverified_state()
    {
        using var db = Context();
        var entity = db.Model.FindEntityType(typeof(RacImprovementTransitionAttestationRecord))!;
        Assert.Equal("ImprovementTransitionAttestations", entity.GetTableName());
        Assert.Equal("rac", entity.GetSchema());
        Assert.Contains(entity.GetIndexes(), i => i.IsUnique &&
            i.Properties.Select(p => p.Name).SequenceEqual(
                new[] { "TransitionRequestId", "Kind", "ActorId" }));
        Assert.Contains(entity.GetForeignKeys(), fk =>
            fk.PrincipalEntityType.ClrType == typeof(RacImprovementTransitionRequestRecord) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task DbContext_blocks_attestation_modification_and_deletion(EntityState state)
    {
        using var db = Context();
        db.Entry(new RacImprovementTransitionAttestationRecord { Id = Guid.NewGuid() }).State = state;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Migration_protects_audit_against_direct_sql_mutations()
    {
        using var db = Context();
        var migration = db.Database.GetMigrations()
            .Single(x => x.EndsWith("_ImprovementTransitionEvidenceDeclarations"));
        var prior = db.Database.GetMigrations().TakeWhile(x => x != migration).Last();
        var script = db.GetService<IMigrator>().GenerateScript(prior, migration);
        Assert.Contains("TR_ImprovementTransitionAttestations_AppendOnly", script);
        Assert.Contains("INSTEAD OF UPDATE, DELETE", script);
        Assert.Contains("CK_ImprovementTransitionAttestations_Status", script);
        Assert.Contains("DECLARED_UNVERIFIED", script);
        Assert.Contains("CREATE UNIQUE INDEX", script);
    }
}
