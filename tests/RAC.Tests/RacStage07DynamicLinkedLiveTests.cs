using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacStage07DynamicLinkedFactAttribute : FactAttribute
{
    public RacStage07DynamicLinkedFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_STAGE07_LINKED_LAB")!="1")
            Skip="Explicit public-data linked laboratory test required.";
    }
}

public sealed class RacStage07DynamicLinkedLiveTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [RacStage07DynamicLinkedFact]
    public async Task RealPublicArchiveFlowsThroughGabrielAndRebecaInOneAssetLaboratory()
    {
        Assert.True(OperatingSystem.IsWindows());
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var http=RacResearchHttpTransport.CreateClient();
        var token=timeout.Token;
        var coverage=await new DanielBinancePublicClient(http).ReadCoverageAsync(token);
        var now=DateTimeOffset.UtcNow;
        // Explicit one-asset laboratory scope only. Never reinterpret incomplete
        // production coverage as complete, never enqueue in the operational DB.
        var candidate=DanielCandidateRanking.Rank(coverage.Observations
            .Where(x=>RacMarketSymbols.IsSupported(x.Symbol)),now).FirstOrDefault();
        Assert.NotNull(candidate);
        var observation=coverage.Observations.Single(x=>x.Symbol==candidate.Symbol);
        Console.WriteLine($"LINKED_LAB_SCOPE=1 SYMBOL={candidate.Symbol} GLOBAL_EXPECTED={coverage.ExpectedMarkets} GLOBAL_ACCEPTED={coverage.Observations.Count}");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_STAGE07_LINKED_LAB_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync(token);
                db.PaperAccounts.Add(new PaperAccount{CashBrl=100,TotalContributionsBrl=100,LastEquityBrl=100,RiskLocked=true,Running=false});
                await db.SaveChangesAsync(token);
            }
            var tasks=new RacAgentTaskStore(factory);
            var messages=new RacAgentMessageStore(factory);
            var discovery=await tasks.EnqueueAsync("rebeca","daniel","MARKET_DISCOVERY",token);
            var claimed=await tasks.ClaimAsync("daniel",token);
            Assert.NotNull(claimed);
            var scopedCoverage=new DanielMarketCoverage([observation],[],[],1);
            await new DanielDiscoveryStore(factory).SaveAsync(discovery.Id,claimed.LeaseId!.Value,
                scopedCoverage.Observations,DateTimeOffset.UtcNow,token,scopedCoverage);
            var report=await new DanielDiscoveryReporter(factory).CreateAsync(discovery.Id,token);
            await tasks.CompleteWithReportAsync(discovery.Id,"daniel",claimed.LeaseId.Value,report,token);
            Guid linked;
            await using(var db=new RacDbContext(options))
                linked=(await db.AgentTasks.SingleAsync(x=>x.Specialist=="gabriel",token)).Id;
            var source=new GabrielDynamicHistoricalSource(new GabrielPublicArchiveClient(http));
            var executor=new GabrielTaskExecutor(tasks,messages,new GabrielResearchReporter(messages),
                _=>throw new InvalidOperationException("Static matrix fallback is forbidden in this test."),
                source.ReadAsync);
            using var worker=new GabrielResearchWorker(executor,NullLogger<GabrielResearchWorker>.Instance);
            await worker.StartAsync(token);
            try
            {
                while(true)
                {
                    await using var db=new RacDbContext(options);
                    if(await db.AgentTasks.AnyAsync(x=>x.Id==linked && x.Status=="Completed",token)) break;
                    await Task.Delay(300,token);
                }
            }
            finally {await worker.StopAsync(CancellationToken.None);}
            var gabriel=Assert.Single(await messages.ReadInboxAsync("rebeca",linked,10,token));
            using var json=JsonDocument.Parse(gabriel.Content);
            Assert.Equal(discovery.Id,json.RootElement.GetProperty("DanielTaskId").GetGuid());
            Assert.Equal(report.Id,json.RootElement.GetProperty("DanielMessageId").GetGuid());
            Assert.Equal(24,json.RootElement.GetProperty("Configurations").GetInt32());
            Assert.Equal(12,json.RootElement.GetProperty("StressRanked").GetInt32());
            Assert.False(json.RootElement.GetProperty("TradingAuthorized").GetBoolean());
            Assert.False(json.RootElement.GetProperty("IndependentValidation").GetBoolean());

            // Empty calendar is a synthetic, non-operational input only; live
            // archive and market observations above come from public Binance data.
            var calendar=new RebecaNewsCalendar();
            var current=DateTimeOffset.UtcNow;
            calendar.Publish(current,[]);
            var publisher=new RebecaMarketAdvisoryPublisher(new RebecaMarketAdvisory(new RebecaMarketEvidenceReader(messages),calendar),messages);
            var publication=await publisher.ReviewAndPublishAsync(discovery.Id,linked,current,TimeSpan.FromMinutes(5),token);
            Assert.True(publication.Published);
            Assert.False(publication.TradingAuthorized);
            await using var check=new RacDbContext(options);
            Assert.Equal(2,await check.AgentTasks.CountAsync(x=>x.Status=="Completed",token));
            Assert.False(await check.TestnetOrders.AnyAsync(token));
            Assert.False(await check.PaperFills.AnyAsync(token));
            Assert.True((await check.PaperAccounts.SingleAsync(token)).RiskLocked);
            Console.WriteLine($"STAGE07_LINKED_LAB_OK SYMBOL={candidate.Symbol} CONFIGURATIONS=24 REAL_ARCHIVE_MONTHS=6 TRADING=false");
        }
        finally {await using var db=new RacDbContext(options); await db.Database.EnsureDeletedAsync();}
    }
}
