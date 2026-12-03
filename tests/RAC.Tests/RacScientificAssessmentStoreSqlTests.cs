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
            var packetInspection=new RacHumanScientificReviewInspection(factory);
            var initialBinding=await binding.ResolveAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
            Assert.NotNull(initialBinding);
            var initialDeclaration=new RAC.Application.RacIndependentReviewerScreening.Declaration("external",initialBinding.ContentSha256,"University","reference",false,false,false);
            var emptyPacket=await packetInspection.PrepareAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
            Assert.Equal("BLOCKED",emptyPacket!.State);
            var packetStore=new RacIndependentReviewerDeclarationStore(factory);
            await packetStore.RecordAsync(initialBinding,initialDeclaration,default);
            var packet=await packetInspection.PrepareAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
            Assert.Equal("HUMAN_INSPECTION_REQUIRED",packet!.State);
            Assert.False(packet.TradingAuthorized);
            await store.RecordAsync(initialBinding,assessment with {Results="updated"}, "DOCUMENTED_UNVERIFIED",default);
            var updatedPacket=await packetInspection.PrepareAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
            Assert.NotEqual(packet.Digest,updatedPacket!.Digest);
            var humanId=Guid.NewGuid();
            var operatorId=Guid.NewGuid();
            var disabledId=Guid.NewGuid();
            await using(var usersDb=new RacDbContext(options))
            {
                usersDb.Users.AddRange(
                    new RAC.Domain.RacUser {Id=humanId,UserName="review-fixture",NormalizedUserName="REVIEW-FIXTURE",PasswordHash="test-only",Role=RAC.Domain.RacRoles.RiskReviewer},
                    new RAC.Domain.RacUser {Id=operatorId,UserName="operator-fixture",NormalizedUserName="OPERATOR-FIXTURE",PasswordHash="test-only",Role=RAC.Domain.RacRoles.Operator},
                    new RAC.Domain.RacUser {Id=disabledId,UserName="disabled-fixture",NormalizedUserName="DISABLED-FIXTURE",PasswordHash="test-only",Role=RAC.Domain.RacRoles.Administrator,Enabled=false});
                await usersDb.SaveChangesAsync();
            }
            var decisionStore=new RacHumanScientificDecisionStore(factory);
            var decisionRequest=new RAC.Application.RacHumanScientificDecision.Request(updatedPacket.Digest!,"REJECT","Synthetic human review");
            Assert.Equal("HUMAN_AUTHORIZATION_REQUIRED",(await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest,humanId.ToString("D"),false,default)).State);
            Assert.Equal("HUMAN_AUTHORIZATION_REQUIRED",(await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest,"ana",true,default)).State);
            Assert.Equal("PACKET_NOT_CURRENT",(await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest with {PacketDigest=packet.Digest!},humanId.ToString("D"),true,default)).State);
            Assert.Equal("HUMAN_AUTHORIZATION_REQUIRED",(await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest,operatorId.ToString("D"),true,default)).State);
            Assert.Equal("HUMAN_AUTHORIZATION_REQUIRED",(await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest,disabledId.ToString("D"),true,default)).State);
            Assert.Equal("HUMAN_AUTHORIZATION_REQUIRED",(await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest,Guid.NewGuid().ToString("D"),true,default)).State);
            var recordedDecision=await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest,humanId.ToString("D"),true,default);
            Assert.Equal("HUMAN_REJECTION_RECORDED",recordedDecision.State);
            Assert.False(recordedDecision.ScientificValidated);
            Assert.False(recordedDecision.SharingAuthorized);
            Assert.False(recordedDecision.TradingAuthorized);
            Assert.Equal("DECISION_ALREADY_RECORDED",(await decisionStore.RecordAsync(memoryId,"knowledge:"+knowledgeId,decisionRequest,humanId.ToString("D"),true,default)).State);
            await using(var decisionDb=new RacDbContext(options))
            {
                var decisionRow=new RAC.Domain.RacHumanScientificDecisionRecord {
                    Id=Guid.NewGuid(),MemoryId=memoryId,EvidenceId="knowledge:"+knowledgeId,
                    PacketDigest=updatedPacket.Digest!,HumanReviewerId="test-human",
                    Decision="ACCEPT_FOR_FURTHER_REVIEW",Justification="Synthetic audit fixture",RecordedUtc=DateTimeOffset.UtcNow};
                decisionDb.HumanScientificDecisions.Add(decisionRow);
                await decisionDb.SaveChangesAsync();
                decisionRow.Justification="changed";
                await Assert.ThrowsAsync<InvalidOperationException>(()=>decisionDb.SaveChangesAsync());
            }
            await using(var decisionDb=new RacDbContext(options))
            {
                Assert.Equal(2,await decisionDb.HumanScientificDecisions.CountAsync());
                await Assert.ThrowsAsync<SqlException>(()=>decisionDb.Database.ExecuteSqlRawAsync("UPDATE rac.HumanScientificDecisions SET Justification='changed'"));
                await Assert.ThrowsAsync<SqlException>(()=>decisionDb.Database.ExecuteSqlRawAsync("DELETE FROM rac.HumanScientificDecisions"));
                var original=await decisionDb.HumanScientificDecisions.AsNoTracking().SingleAsync(x=>x.HumanReviewerId=="test-human");
                Assert.Equal("Synthetic audit fixture",original.Justification);
                original.Id=Guid.NewGuid();
                decisionDb.HumanScientificDecisions.Add(original);
                await Assert.ThrowsAsync<DbUpdateException>(()=>decisionDb.SaveChangesAsync());
            }
            var stale = await binding.ResolveAsync(memoryId, "ana", "knowledge:" + knowledgeId, default);
            Assert.NotNull(stale);
            await using (var db = new RacDbContext(options))
            {
                var source = await db.ResearchKnowledge.SingleAsync(x => x.Id == knowledgeId);
                source.Evidence += " changed";
                await db.SaveChangesAsync();
            }
            var inspection=new RacIndependentReviewerInspection(factory);
            var current=await binding.ResolveAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
            Assert.NotNull(current);
            var declaration=new RAC.Application.RacIndependentReviewerScreening.Declaration("external",current.ContentSha256,"University","reference",false,false,false);
            var screened=await inspection.InspectAsync(memoryId,"ana","knowledge:"+knowledgeId,declaration,default);
            Assert.NotNull(screened);
            Assert.Equal("DECLARED_UNVERIFIED",screened.State);
            Assert.False(screened.IndependenceVerified);
            var internalReviewer=await inspection.InspectAsync(memoryId,"ana","knowledge:"+knowledgeId,declaration with {ReviewerId="gabriel"},default);
            Assert.Contains("REVIEWER_NOT_INDEPENDENT",internalReviewer!.Reasons);
            var outdated=await inspection.InspectAsync(memoryId,"ana","knowledge:"+knowledgeId,declaration with {SourceSha256=stale!.ContentSha256},default);
            Assert.Contains("SOURCE_NOT_BOUND",outdated!.Reasons);
            var declarationStore=new RacIndependentReviewerDeclarationStore(factory);
            var receipt=await declarationStore.RecordAsync(current!,declaration,default);
            Assert.Equal("DECLARED_UNVERIFIED",receipt.State);
            Assert.False(receipt.IndependenceVerified);
            Assert.False(receipt.ScientificValidated);
            Assert.False(receipt.SharingAuthorized);
            Assert.False(receipt.TradingAuthorized);
            var blocked=await declarationStore.RecordAsync(current!,declaration with {ReviewerId="gabriel"},default);
            Assert.Equal("SCREENING_BLOCKED",blocked.State);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>declarationStore.RecordAsync(stale!,declaration,default));
            await using(var auditDb=new RacDbContext(options))
            {
                var row=await auditDb.IndependentReviewerDeclarations.SingleAsync(x=>x.Id==receipt.Id);
                Assert.Equal("ana",row.SubmittedBy);
                Assert.Equal(current!.ContentSha256,row.SourceSha256);
                Assert.Equal(3,await auditDb.IndependentReviewerDeclarations.CountAsync());
                row.ScreeningStatus="SCREENING_BLOCKED";
                await Assert.ThrowsAsync<InvalidOperationException>(()=>auditDb.SaveChangesAsync());
            }
            await using(var auditDb=new RacDbContext(options))
            {
                await Assert.ThrowsAsync<SqlException>(()=>auditDb.Database.ExecuteSqlRawAsync("UPDATE rac.IndependentReviewerDeclarations SET ScreeningStatus='SCREENING_BLOCKED'"));
                await Assert.ThrowsAsync<SqlException>(()=>auditDb.Database.ExecuteSqlRawAsync("DELETE FROM rac.IndependentReviewerDeclarations"));
                Assert.Equal(3,await auditDb.IndependentReviewerDeclarations.CountAsync());
                Assert.False(await auditDb.CollectiveMemoryReviews.AnyAsync());
                Assert.False(await auditDb.TestnetOrders.AnyAsync());
            }
            Assert.Null(await inspection.InspectAsync(memoryId,"ana","knowledge:0",declaration,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>inspection.InspectAsync(memoryId,"gabriel","knowledge:"+knowledgeId,declaration,default));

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
