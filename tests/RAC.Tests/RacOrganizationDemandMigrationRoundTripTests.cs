using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationDemandMigrationRoundTripTests
{
    private const string Previous = "20261223172000_KnowledgeAclReceipts";
    private const string Current = "20261227000000_OrganizationDemandEvaluationEvidence";

    [Fact]
    public async Task Migration63RoundTripPreservesExistingSyntheticDemandAndNoBackfill()
    {
        if(!OperatingSystem.IsWindows()) return;
        var database = "RAC_MIGRATION63_ROUNDTRIP_" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=" + database +
            ";Integrated Security=True;TrustServerCertificate=True;Pooling=False").Options;
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var when = DateTimeOffset.UtcNow.AddMinutes(-4);
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync(Previous);
                var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                Assert.Equal(62, migrations.Length);
                Assert.Equal(Previous, migrations.Last());
                db.OrganizationDemandEvaluations.AddRange(
                    new RacOrganizationDemandEvaluation { Id = a, RecordedUtc = when, HasGap = true },
                    new RacOrganizationDemandEvaluation { Id = b, RecordedUtc = when.AddMinutes(1), HasGap = false });
                await db.SaveChangesAsync();
            }

            async Task VerifyLegacyAsync(RacDbContext db)
            {
                var rows = await db.OrganizationDemandEvaluations.AsNoTracking().OrderBy(x => x.RecordedUtc).ToListAsync();
                Assert.Equal(2, rows.Count);
                Assert.Equal(a, rows[0].Id);
                Assert.True(rows[0].HasGap);
                Assert.Equal(when, rows[0].RecordedUtc);
                Assert.Equal(b, rows[1].Id);
                Assert.False(rows[1].HasGap);
                Assert.Equal(when.AddMinutes(1), rows[1].RecordedUtc);
                Assert.False(await db.Orders.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
            }

            await using (var db = new RacDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync(Current);
                var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                Assert.Equal(63, migrations.Length);
                Assert.Equal(Current, migrations.Last());
                // Latest compiled assembly/model consistency is independent of this historical target.
                Assert.False(db.Database.HasPendingModelChanges());
                Assert.Empty(await db.OrganizationDemandEvaluationEvidence.AsNoTracking().ToListAsync());
                await VerifyLegacyAsync(db);
            }

            await using (var db = new RacDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync(Previous);
                var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                Assert.Equal(62, migrations.Length);
                Assert.Equal(Previous, migrations.Last());
                await VerifyLegacyAsync(db);
            }

            await using (var db = new RacDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync(Current);
                var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                Assert.Equal(63, migrations.Length);
                Assert.Equal(Current, migrations.Last());
                // Latest compiled assembly/model consistency is independent of this historical target.
                Assert.False(db.Database.HasPendingModelChanges());
                Assert.Empty(await db.OrganizationDemandEvaluationEvidence.AsNoTracking().ToListAsync());
                await VerifyLegacyAsync(db);
            }
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
