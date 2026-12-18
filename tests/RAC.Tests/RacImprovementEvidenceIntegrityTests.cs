using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacImprovementEvidenceIntegrityTests
{
    private static RacDbContext Context() => new(new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_Hash_Only_Model;Integrated Security=True;TrustServerCertificate=True")
        .Options);

    [Fact]
    public void Integrity_model_is_unique_and_never_means_ownership_authorized()
    {
        using var db = Context();
        var entity = db.Model.FindEntityType(typeof(RacImprovementEvidenceIntegrityRecord))!;
        Assert.Equal("ImprovementEvidenceIntegrity", entity.GetTableName());
        Assert.Equal("rac", entity.GetSchema());
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(p => p.Name).SequenceEqual(new[] { "AttestationId" }));
        Assert.Contains(entity.GetForeignKeys(), fk =>
            fk.PrincipalEntityType.ClrType == typeof(RacImprovementTransitionAttestationRecord) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);
        Assert.Equal("HASH_MATCH_ONLY", new RacImprovementEvidenceIntegrityRecord().Result);
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task Change_tracker_blocks_integrity_receipt_changes(EntityState state)
    {
        using var db = Context();
        db.Entry(new RacImprovementEvidenceIntegrityRecord { Id = Guid.NewGuid() }).State = state;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Migration_has_append_only_sql_trigger_and_size_guards()
    {
        using var db = Context();
        var migration = db.Database.GetMigrations()
            .Single(x => x.EndsWith("_ImprovementEvidenceIntegrityChecks"));
        var prior = db.Database.GetMigrations().TakeWhile(x => x != migration).Last();
        var script = db.GetService<IMigrator>().GenerateScript(prior, migration);
        Assert.Contains("TR_ImprovementEvidenceIntegrity_AppendOnly", script);
        Assert.Contains("INSTEAD OF UPDATE, DELETE", script);
        Assert.Contains("HASH_MATCH_ONLY", script);
        Assert.Contains("BETWEEN 1 AND 1048576", script);
        Assert.Contains("CREATE UNIQUE INDEX", script);
    }
}
