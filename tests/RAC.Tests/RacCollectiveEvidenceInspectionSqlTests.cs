using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectiveEvidenceInspectionSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task InspectsPersistedSourcesWithoutGrantingPermissions()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_INSPECTION_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            var now=DateTimeOffset.UtcNow;
            var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
            var hash=new string('A',64);
            var month=new DateOnly(2026,5,1);
            var engine=ResearchExperimentReplay.HistoricalEngineVersion;
            var executionId=ResearchExperimentExecutionIdentity.Create(row,hash,month,engine);
            var invalidId=new string('B',64);
            long knowledgeId;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/inspection",Title="Synthetic research",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi="10.1234/inspection",Category="METHOD",Term="Inspection",Evidence="Synthetic evidence",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                var result=ResearchExperimentReplay.Run(Enumerable.Repeat(new ResearchExperimentReplay.Minute(100,100,1000000),31*1440).ToArray(),row.Parameters);
                db.ResearchQuantitativeExecutions.Add(new ResearchQuantitativeExecutionRecord{
                    ExecutionId=executionId,ConfigurationId=ResearchExperimentIdentity.Create(row),
                    SourceSha256=hash,Symbol=row.Symbol,Month=month,EngineVersion=engine,
                    ParametersJson=JsonSerializer.Serialize(row.Parameters),ResultJson=JsonSerializer.Serialize(result),RecordedUtc=now});
                db.ResearchQuantitativeExecutions.Add(new ResearchQuantitativeExecutionRecord{
                    ExecutionId=invalidId,ConfigurationId=new string('C',64),SourceSha256=hash,
                    Symbol=row.Symbol,Month=month,EngineVersion=engine,ParametersJson="{}",ResultJson="{}",RecordedUtc=now});
                await db.SaveChangesAsync();
                knowledgeId=knowledge.Id;
            }
            var store=new RacCollectiveMemoryStore(factory);
            var knowledgeMemory=await store.RegisterAsync("rebeca",knowledgeId,null,default);
            var validMemory=await store.RegisterAsync("gabriel",null,executionId,default);
            var invalidMemory=await store.RegisterAsync("gabriel",null,invalidId,default);
            var service=new RacCollectiveEvidenceInspection(factory);
            foreach(var item in new[]{
                (knowledgeMemory,"KNOWLEDGE","NOT_ESTABLISHED"),
                (validMemory,"QUANTITATIVE_EXECUTION","STRUCTURE_VALID"),
                (invalidMemory,"QUANTITATIVE_EXECUTION","STRUCTURE_INVALID")})
            {
                var inspection=await service.InspectAsync(item.Item1,default);
                Assert.Equal(item.Item2,inspection.SourceType);
                Assert.Equal(item.Item3,inspection.StructuralStatus);
                Assert.Equal("SOURCE_EXISTS",inspection.Classification.SourceStatus);
                Assert.Equal("NOT_ESTABLISHED",inspection.Classification.IntegrityStatus);
                Assert.Equal("NOT_ESTABLISHED",inspection.Classification.ReplayStatus);
                Assert.Equal("NOT_ESTABLISHED",inspection.Classification.ScientificStatus);
                Assert.Equal("NOT_ESTABLISHED",inspection.Classification.ReviewStatus);
                Assert.False(inspection.Classification.SharingAuthorized);
                Assert.False(inspection.Classification.TradingAuthorized);
            }
            foreach(var id in new[]{Guid.Empty,Guid.NewGuid()})
            {
                var missing=await service.InspectAsync(id,default);
                Assert.Equal("SOURCE_MISSING",missing.Classification.SourceStatus);
                Assert.False(missing.Classification.SharingAuthorized);
            }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.InspectAsync(validMemory,new CancellationToken(true)));
            await using var check=new RacDbContext(options);
            Assert.Equal(3,await check.CollectiveMemory.CountAsync());
            Assert.False(await check.CollectiveMemoryReviews.AnyAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
