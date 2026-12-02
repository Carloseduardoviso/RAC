using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectivePublicQuantitativeSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [RacArchiveLiveFact]
    public async Task PersistedPublicEvidenceReproducesWithoutAuthorization()
    {
        Assert.True(OperatingSystem.IsWindows());
        using var http=RacResearchHttpTransport.CreateClient();
        var row=ResearchExperimentPlan.Build(["BTCUSDT"])[0];
        var month=new DateOnly(2026,5,1);
        var archive=await new GabrielPublicArchiveClient(http).ReadAsync(row.Symbol,month.Year,month.Month,default);
        var data=GabrielHistoricalArchiveReader.Read(row.Symbol,month.Year,month.Month,archive.Bytes,archive.Sha256);
        var engine=ResearchExperimentReplay.HistoricalEngineVersion;
        var record=new ResearchQuantitativeExecutionRecord{
            ConfigurationId=ResearchExperimentIdentity.Create(row),
            ExecutionId=ResearchExperimentExecutionIdentity.Create(row,archive.Sha256,month,engine),
            SourceSha256=archive.Sha256,Symbol=row.Symbol,Month=month,EngineVersion=engine,
            ParametersJson=JsonSerializer.Serialize(row.Parameters),
            ResultJson=JsonSerializer.Serialize(ResearchExperimentReplay.Run(data,row.Parameters)),
            RecordedUtc=DateTimeOffset.UtcNow};
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_LIVE_REPLAY_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.ResearchQuantitativeExecutions.Add(record);
                await db.SaveChangesAsync();
            }
            var id=await new RacCollectiveMemoryStore(factory).RegisterAsync("gabriel",null,record.ExecutionId,default);
            var result=await RacCollectiveEvidenceReplayInspection.InspectPublicAsync(factory,id,default);
            Assert.Equal("SOURCE_EXISTS",result.SourceStatus);
            Assert.Equal("REPORTED_VERIFIED",result.IntegrityStatus);
            Assert.Equal("REPORTED_REPRODUCED",result.ReplayStatus);
            Assert.Equal("NOT_ESTABLISHED",result.ReviewStatus);
            Assert.False(result.SharingAuthorized);
            Assert.False(result.TradingAuthorized);
            await using var check=new RacDbContext(options);
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.Equal(record.ResultJson,(await check.ResearchQuantitativeExecutions.SingleAsync()).ResultJson);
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
