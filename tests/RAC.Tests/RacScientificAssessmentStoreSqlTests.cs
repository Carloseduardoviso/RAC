using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacScientificAssessmentStoreSqlTests
{
    [Fact]
    public async Task AuthenticatedAssessmentsArePersistedAsAppendOnlyAuditWithoutApprovals()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_SCIENTIFIC_AUDIT_" + Guid.NewGuid().ToString("N") +
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory = new Factory(options);
        try
        {
            long knowledgeId;
            await using (var db = new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                var now = DateTimeOffset.UtcNow;
                db.ResearchPublications.Add(new ResearchPublicationRecord
                {
                    Doi = "10.1234/scientific-audit", Title = "Synthetic audit fixture",
                    AuthorsJson = "[]", DiscoveredUtc = now
                });
                var knowledge = new ResearchKnowledgeRecord
                {
                    Doi = "10.1234/scientific-audit", Category = "METHOD",
                    Term = "Audit fixture", Evidence = "Synthetic source content", ExtractedUtc = now
                };
                db.ResearchKnowledge.Add(knowledge);
                await db.SaveChangesAsync();
                knowledgeId = knowledge.Id;
            }

            var memoryId = await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca", knowledgeId, null, default);
            await using (var db = new RacDbContext(options))
            {
                foreach (var id in new[] { "ana", "rebeca", "carlos" })
                {
                    var member = await db.OrganizationMembers.SingleAsync(x => x.Id == id);
                    member.State = "ACTIVE";
                }
                await db.SaveChangesAsync();
            }

            var binding = new RacCollectiveReviewBinding(factory);
            var store = new RacScientificAssessmentStore(factory);
            var assessment = new RAC.Application.RacScientificReviewChecklist.Assessment(
                "hypothesis", "methodology", "dataset", "results", "limitations", "replication", "applicability");

            foreach (var reviewer in new[] { "ana", "rebeca", "carlos" })
            {
                var evidence = await binding.ResolveAsync(memoryId, reviewer, "knowledge:" + knowledgeId, default);
                Assert.NotNull(evidence);
                var record = await store.RecordAsync(evidence!, assessment, "DOCUMENTED_UNVERIFIED", default);
                Assert.Equal(memoryId, record.MemoryId);
                Assert.Equal(reviewer, record.ReviewerId);
                Assert.Equal("knowledge:" + knowledgeId, record.EvidenceId);
                Assert.Matches("^[A-F0-9]{64}$", record.SourceSha256);
                Assert.Equal("DOCUMENTED_UNVERIFIED", record.AssessmentStatus);
                Assert.False(record.ScientificValidated);
                Assert.False(record.SharingAuthorized);
                Assert.False(record.TradingAuthorized);
            }

            await using (var db = new RacDbContext(options))
            {
                var records = await db.ScientificAssessments.AsNoTracking().OrderBy(x => x.ReviewerId).ToListAsync();
                Assert.Equal(new[] { "ana", "carlos", "rebeca" }, records.Select(x => x.ReviewerId));
                Assert.All(records, x => Assert.Equal("DOCUMENTED_UNVERIFIED", x.AssessmentStatus));
                Assert.Equal(0, await db.CollectiveMemoryReviews.CountAsync());
                Assert.Equal(0, await db.TestnetOrders.CountAsync());

                var tracked = await db.ScientificAssessments.FirstAsync();
                tracked.AssessmentStatus = "INCOMPLETE";
                await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            }

            await using (var db = new RacDbContext(options))
            {
                await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                    "UPDATE rac.ScientificAssessments SET AssessmentStatus='INCOMPLETE'"));
                await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                    "DELETE FROM rac.ScientificAssessments"));
                Assert.Equal(3, await db.ScientificAssessments.CountAsync());
            }

            var consensus=await store.InspectConsensusAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
            Assert.NotNull(consensus);
            Assert.Equal("DOCUMENTED_CONSENSUS_UNVERIFIED",consensus.State);
            Assert.False(consensus.SharingAuthorized);
            Assert.False(consensus.TradingAuthorized);
            var stale = await binding.ResolveAsync(memoryId, "ana", "knowledge:" + knowledgeId, default);
            Assert.NotNull(stale);
            await using (var db = new RacDbContext(options))
            {
                var source = await db.ResearchKnowledge.SingleAsync(x => x.Id == knowledgeId);
                source.Evidence += " changed";
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.RecordAsync(stale!, assessment, "DOCUMENTED_UNVERIFIED", default));
        }
        finally
        {
            await using var db = new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
}
