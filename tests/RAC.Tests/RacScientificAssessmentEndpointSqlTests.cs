using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacScientificAssessmentEndpointSqlTests
{
    [Fact]
    public async Task AuthenticatedLeadershipCanRecordAndReadAuditButCannotApproveOrTrade()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_SCIENTIFIC_ENDPOINT_" + Guid.NewGuid().ToString("N") +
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
                    Doi = "10.1234/scientific-endpoint", Title = "Synthetic endpoint fixture",
                    AuthorsJson = "[]", DiscoveredUtc = now
                });
                var knowledge = new ResearchKnowledgeRecord
                {
                    Doi = "10.1234/scientific-endpoint", Category = "METHOD",
                    Term = "Endpoint fixture", Evidence = "Synthetic source content", ExtractedUtc = now
                };
                db.ResearchKnowledge.Add(knowledge);
                await db.SaveChangesAsync();
                knowledgeId = knowledge.Id;
            }

            var memoryId = await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca", knowledgeId, null, default);
            await using (var db = new RacDbContext(options))
            {
                var ana = await db.OrganizationMembers.SingleAsync(x => x.Id == "ana");
                ana.State = "ACTIVE";
                await db.SaveChangesAsync();
            }

            var binding = new RacCollectiveReviewBinding(factory);
            var verifier = new RacScientificEvidenceVerifier(binding);
            var store = new RacScientificAssessmentStore(factory);
            var assessment = new RacAgentAuthentication.ScientificAssessmentRequest(
                "knowledge:" + knowledgeId,
                new RAC.Application.RacScientificReviewChecklist.Assessment(
                    "hypothesis", "methodology", "dataset", "results", "limitations", "replication", "applicability"));
            var anaPrincipal = Agent("ana", "COORDINATION");

            Assert.Equal(401, ((IStatusCodeHttpResult)await RacAgentAuthentication.RecordScientificAssessmentAsync(
                memoryId, assessment, new ClaimsPrincipal(), binding, verifier, store, default)).StatusCode);
            Assert.Equal(403, ((IStatusCodeHttpResult)await RacAgentAuthentication.RecordScientificAssessmentAsync(
                memoryId, assessment, Agent("daniel", "COORDINATION"), binding, verifier, store, default)).StatusCode);

            var recorded = await RacAgentAuthentication.RecordScientificAssessmentAsync(
                memoryId, assessment, anaPrincipal, binding, verifier, store, default);
            Assert.Equal(201, ((IStatusCodeHttpResult)recorded).StatusCode);
            using (var body = System.Text.Json.JsonDocument.Parse(
                System.Text.Json.JsonSerializer.Serialize(((IValueHttpResult)recorded).Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))))
            {
                Assert.Equal("ana", body.RootElement.GetProperty("reviewerId").GetString());
                Assert.Equal("DOCUMENTED_UNVERIFIED", body.RootElement.GetProperty("assessmentStatus").GetString());
                Assert.False(body.RootElement.GetProperty("scientificValidated").GetBoolean());
                Assert.False(body.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
                Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            }

            Assert.Equal(401,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadScientificConsensusAsync(memoryId,assessment.EvidenceId,new ClaimsPrincipal(),store,default)).StatusCode);
            Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadScientificConsensusAsync(memoryId,assessment.EvidenceId,Agent("daniel","COORDINATION"),store,default)).StatusCode);
            Assert.Equal(409,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadScientificConsensusAsync(memoryId,"knowledge:0",anaPrincipal,store,default)).StatusCode);
            var consensus=await RacAgentAuthentication.ReadScientificConsensusAsync(memoryId,assessment.EvidenceId,anaPrincipal,store,default);
            Assert.Equal(200,((IStatusCodeHttpResult)consensus).StatusCode);
            var result=Assert.IsType<RAC.Application.RacScientificReviewConsensus.Result>(((IValueHttpResult)consensus).Value);
            Assert.Equal("PENDING_REVIEWERS",result.State);
            Assert.Equal(new[]{"rebeca","carlos"},result.MissingReviewers);
            Assert.False(result.TradingAuthorized);
            var history = await RacAgentAuthentication.ReadScientificAssessmentsAsync(
                memoryId, anaPrincipal, store, default);
            Assert.Equal(200, ((IStatusCodeHttpResult)history).StatusCode);
            using (var body = System.Text.Json.JsonDocument.Parse(
                System.Text.Json.JsonSerializer.Serialize(((IValueHttpResult)history).Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))))
            {
                Assert.Equal(1, body.RootElement.GetProperty("records").GetArrayLength());
                Assert.False(body.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
                Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            }

            Assert.Equal(403, ((IStatusCodeHttpResult)await RacAgentAuthentication.ReadScientificAssessmentsAsync(
                memoryId, Agent("daniel", "COORDINATION"), store, default)).StatusCode);
            Assert.Equal(400, ((IStatusCodeHttpResult)await RacAgentAuthentication.ReadScientificAssessmentsAsync(
                memoryId, anaPrincipal, store, default, 501)).StatusCode);

            await using var check = new RacDbContext(options);
            Assert.Equal(1, await check.ScientificAssessments.CountAsync());
            Assert.Equal(0, await check.CollectiveMemoryReviews.CountAsync());
            Assert.Equal(0, await check.TestnetOrders.CountAsync());
        }
        finally
        {
            await using var db = new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static ClaimsPrincipal Agent(string id, string role) => new(new ClaimsIdentity(new[]
    {
        new Claim("rac_agent_id", id),
        new Claim("rac_agent_authenticated", "true"),
        new Claim(ClaimTypes.NameIdentifier, id),
        new Claim(ClaimTypes.Role, role)
    }, RacAgentAuthentication.Scheme));

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
}
