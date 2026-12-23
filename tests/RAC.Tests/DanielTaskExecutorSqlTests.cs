using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;
using System.Net;
namespace RAC.Tests;

public sealed class DanielTaskExecutorSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class Handler(bool empty=false,bool complete=false,int universe=0):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get,request.Method);
            // Fictional, size-matched provider universe. Only ABC is a research candidate.
            if(universe>0)
            {
                var symbols=Enumerable.Range(0,universe).Select(i=>i==0?"ABCUSDT":$"SIM{i:D4}USDT").ToArray();
                var now=DateTimeOffset.UtcNow;
                var payload=request.RequestUri!.AbsolutePath.EndsWith("exchangeInfo")
                    ? System.Text.Json.JsonSerializer.Serialize(new {symbols=symbols.Select(symbol=>new {symbol,status="TRADING",quoteAsset="USDT",isSpotTradingAllowed=true})})
                    : System.Text.Json.JsonSerializer.Serialize(symbols.Take(complete?universe:universe-1).Select((symbol,i)=>new
                    {
                        symbol,lowPrice="100",highPrice="103",quoteVolume=i==0?"2000000":"1",bidPrice="101",askPrice="101.1",
                        closeTime=(!complete && i==1?now.AddMinutes(-3):!complete && i==2?now.AddMinutes(3):now).ToUnixTimeMilliseconds()
                    }));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(payload)});
            }
            var body=request.RequestUri!.AbsolutePath.EndsWith("exchangeInfo")
                ? """{"symbols":[{"symbol":"ABCUSDT","status":"TRADING","quoteAsset":"USDT","isSpotTradingAllowed":true},{"symbol":"MISSINGUSDT","status":"TRADING","quoteAsset":"USDT","isSpotTradingAllowed":true}]}"""
                : """[{"symbol":"ABCUSDT","lowPrice":"100","highPrice":"103","quoteVolume":"2000000","bidPrice":"101","askPrice":"101.1","closeTime":TIME}]"""
                    .Replace("TIME",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            if(complete && request.RequestUri!.AbsolutePath.EndsWith("exchangeInfo")) body="""{"symbols":[{"symbol":"ABCUSDT","status":"TRADING","quoteAsset":"USDT","isSpotTradingAllowed":true}]}""";
            if(empty && !request.RequestUri!.AbsolutePath.EndsWith("exchangeInfo")) body="[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)});
        }
    }
    [Theory] [InlineData(false,false,0)] [InlineData(true,false,0)] [InlineData(false,true,0)] [InlineData(false,true,538)] [InlineData(false,true,541)] [InlineData(false,false,538)] [InlineData(false,false,541)] public async Task ExecutesResearchAndPublishesReport(bool empty,bool complete,int universe)
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_DANIEL_EXEC_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var factory=new Factory(options);
            var tasks=new RacAgentTaskStore(factory);
            var task=await tasks.EnqueueAsync("rebeca","daniel","MARKET_DISCOVERY",default);
            using var http=new HttpClient(new Handler(empty,complete,universe));
            var executor=new DanielTaskExecutor(factory,new DanielBinancePublicClient(http),tasks,
                new DanielDiscoveryStore(factory),new DanielDiscoveryReporter(factory));
            Assert.True(await executor.ExecuteNextAsync(default));
            Assert.False(await executor.ExecuteNextAsync(default));
            await using var check=new RacDbContext(options);
            Assert.Equal("Completed",(await check.AgentTasks.SingleAsync(x=>x.Id==task.Id)).Status);
            Assert.Equal(empty?0:1,(await check.DanielDiscoveries.SingleAsync()).CandidateCount);
            var snapshot=(await check.DanielDiscoveries.SingleAsync()).ResearchSnapshotJson!;
            Assert.Contains("DANIEL_COVERAGE_V1",snapshot);
            if(!complete && universe==0) Assert.Contains("MISSINGUSDT",snapshot);
            if(universe>0)
            {
                using var coverage=System.Text.Json.JsonDocument.Parse(snapshot);
                var root=coverage.RootElement;
                Assert.Equal(universe,root.GetProperty("ExpectedMarkets").GetInt32());
                var decisions=root.GetProperty("Snapshot").GetProperty("Decisions");
                Assert.Equal(complete?universe:universe-3,decisions.GetArrayLength());
                Assert.Equal(complete?0:1,root.GetProperty("MissingTickers").GetArrayLength());
                Assert.Equal(complete?0:2,root.GetProperty("RejectedTickers").GetArrayLength());
                Assert.False(root.GetProperty("TradingAuthorized").GetBoolean());
                if(!complete)
                {
                    Assert.Equal($"SIM{universe-1:D4}USDT",root.GetProperty("MissingTickers")[0].GetString());
                    Assert.Equal(new[]{"SIM0001USDT","SIM0002USDT"},root.GetProperty("RejectedTickers").EnumerateArray().Select(x=>x.GetString()));
                    Assert.All(root.GetProperty("RejectionReasons").EnumerateArray(),x=>Assert.Equal("STALE_OR_FUTURE_DATA",x.GetProperty("Value").GetString()));
                }
            }
            var report=await check.AgentMessages.SingleAsync();
            using var json=System.Text.Json.JsonDocument.Parse(report.Content);
            Assert.Equal(empty?"NO_VALID_OBSERVATIONS":complete?"RESEARCH_CANDIDATES_AVAILABLE":"PARTIAL_COVERAGE",json.RootElement.GetProperty("CoverageStatus").GetString());
            Assert.False(json.RootElement.GetProperty("TradingAuthorized").GetBoolean());
            var replay=await new DanielDiscoveryReporter(factory).CreateAsync(task.Id,default);
            Assert.Equal(report.Id,replay.Id);
            Assert.Equal(report.Content,replay.Content);
            var linked=await check.AgentTasks.Where(x=>x.Specialist=="gabriel").ToListAsync();
            if(complete)
            {
                var next=Assert.Single(linked);
                Assert.Equal("Pending",next.Status);
                Assert.Equal("rebeca",next.Leader);
                Assert.Equal("QUANTITATIVE_RESEARCH:"+task.Id.ToString("N"),next.Description);
            }
            else Assert.Empty(linked);
            var reader=new GabrielDiscoveryEvidenceReader(new RebecaMarketEvidenceReader(new RacAgentMessageStore(factory)));
            if(complete)
            {
                var evidence=await reader.ReadAsync(task.Id,DateTimeOffset.UtcNow,default);
                Assert.Equal(report.Id,evidence.MessageId);
                Assert.Equal("ABCUSDT",Assert.Single(evidence.Candidates).Symbol);
                Assert.Equal("MATRIX_EVIDENCE_MISSING",Assert.Single(GabrielDiscoveryResearch.Assess(evidence,[])).Status);
                Assert.False(evidence.TradingAuthorized);
                await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(task.Id,DateTimeOffset.UtcNow.AddMinutes(16),default));
                var months=new[]{"2026-05","2026-06","2026-07","2026-08","2026-09","2026-10"};
                var rows=RAC.Application.ResearchExperimentPlan.Build().SelectMany(p=>months.Select(m=>
                    new RAC.Application.GabrielExperimentMatrix.Row(m,"EXPLORATORY",p.Symbol,p.Parameters,new(-1m,2m,5,2,0.5m,1m,false)))).ToArray();
                var matrix=System.Text.Json.JsonSerializer.Serialize(new {Mode="RESEARCH_ONLY",TradingAuthorized=false,IndependentValidation=false,Rows=rows});
                var messages=new RacAgentMessageStore(factory);
                var gabriel=new GabrielTaskExecutor(tasks,messages,new GabrielResearchReporter(messages),_=>Task.FromResult(matrix));
                // Recover a linked task interrupted before report publication.
                var interrupted=await tasks.ClaimAsync("gabriel",default);
                Assert.NotNull(interrupted);
                Assert.Equal(linked.Single().Id,interrupted.Id);
                await using(var expiry=new RacDbContext(options))
                {
                    var pending=await expiry.AgentTasks.SingleAsync(x=>x.Id==interrupted.Id);
                    pending.LeaseUntilUtc=DateTimeOffset.UtcNow.AddSeconds(-1);
                    await expiry.SaveChangesAsync();
                }
                Assert.Equal(1,await tasks.RecoverExpiredAsync(default));
                var competing=new GabrielTaskExecutor(tasks,messages,new GabrielResearchReporter(messages),_=>Task.FromResult(matrix));
                var outcomes=await Task.WhenAll(gabriel.ExecuteNextAsync(default),competing.ExecuteNextAsync(default));
                Assert.Single(outcomes,x=>x);
                Assert.False(await gabriel.ExecuteNextAsync(default));
                var quantitative=Assert.Single(await messages.ReadInboxAsync("rebeca",linked.Single().Id,10,default));
                using var quantitativeJson=System.Text.Json.JsonDocument.Parse(quantitative.Content);
                Assert.Equal(report.Id,quantitativeJson.RootElement.GetProperty("DanielMessageId").GetGuid());
                Assert.Equal(task.Id,quantitativeJson.RootElement.GetProperty("DanielTaskId").GetGuid());
                Assert.False(quantitativeJson.RootElement.GetProperty("TradingAuthorized").GetBoolean());
                await using var completed=new RacDbContext(options);
                Assert.Equal(2,await completed.AgentTasks.CountAsync(x=>x.Status=="Completed"));
                Assert.Equal(2,await completed.AgentMessages.CountAsync());
                Assert.Equal(2,(await completed.AgentTasks.SingleAsync(x=>x.Id==interrupted.Id)).Attempts);
                Assert.False(await completed.TestnetOrders.AnyAsync());
                Assert.False(await completed.Orders.AnyAsync());
                Assert.False(await completed.PaperFills.AnyAsync());
            }
            else await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(task.Id,DateTimeOffset.UtcNow,default));
            Assert.False(await check.TestnetOrders.AnyAsync());
            Assert.False(await check.Orders.AnyAsync());
            Assert.False(await check.PaperFills.AnyAsync());
            Assert.Equal(task.Id,(await check.AgentMessages.SingleAsync(x=>x.Sender=="daniel")).CorrelationId);
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
    [Fact]
    public async Task LivePublicDiscoveryHomologation()
    {
        if(!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("RAC_DANIEL_LIVE_PROBE")!="1") return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_DANIEL_EXEC_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var factory=new Factory(options);
            var tasks=new RacAgentTaskStore(factory);
            var task=await tasks.EnqueueAsync("rebeca","daniel","MARKET_DISCOVERY",default);
            using var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false }) { MaxResponseContentBufferSize=32*1024*1024 };
            var executor=new DanielTaskExecutor(factory,new DanielBinancePublicClient(http),tasks,
                new DanielDiscoveryStore(factory),new DanielDiscoveryReporter(factory));
            Assert.True(await executor.ExecuteNextAsync(default));
            Assert.False(await executor.ExecuteNextAsync(default));
            await using var check=new RacDbContext(options);
            Assert.Equal("Completed",(await check.AgentTasks.SingleAsync(x=>x.Id==task.Id)).Status);
            var discovery=await check.DanielDiscoveries.SingleAsync(); Assert.InRange(discovery.CandidateCount,0,20); Console.WriteLine("LIVE_CANDIDATES="+discovery.CandidateCount);
            Assert.Equal(task.Id,(await check.AgentMessages.SingleAsync(x=>x.Sender=="daniel")).CorrelationId);
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
    [Fact]
    public async Task RecoversPersistedDiscoveryAfterExpiredLease()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_DANIEL_EXEC_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var factory=new Factory(options);
            var tasks=new RacAgentTaskStore(factory);
            var task=await tasks.EnqueueAsync("rebeca","daniel","MARKET_DISCOVERY",default);
            using var http=new HttpClient(new Handler());
            var executor=new DanielTaskExecutor(factory,new DanielBinancePublicClient(http),tasks,
                new DanielDiscoveryStore(factory),new DanielDiscoveryReporter(factory));
                        // Simulate interruption after persistence but before report publication.
            var claimed=(await tasks.ClaimAsync("daniel",default))!;
            var now=DateTimeOffset.UtcNow;
            await new DanielDiscoveryStore(factory).SaveAsync(task.Id,claimed.LeaseId!.Value,
                new[]{new RAC.Application.DanielMarketObservation("ABCUSDT",true,2000000m,100m,100.1m,3m,now)},now,default);
            await using(var interrupted=new RacDbContext(options))
            {
                var row=await interrupted.AgentTasks.SingleAsync();
                row.UpdatedUtc=now.AddMinutes(-10);
                row.LeaseUntilUtc=now.AddMinutes(-5);
                await interrupted.SaveChangesAsync();
            }
            Assert.Equal(1,await tasks.RecoverExpiredAsync(default));
            Assert.True(await executor.ExecuteNextAsync(default));
            Assert.False(await executor.ExecuteNextAsync(default));
            await using var check=new RacDbContext(options);
            Assert.Equal("Completed",(await check.AgentTasks.SingleAsync(x=>x.Id==task.Id)).Status);
            Assert.Equal(1,(await check.DanielDiscoveries.SingleAsync()).CandidateCount);
            Assert.Equal(task.Id,(await check.AgentMessages.SingleAsync(x=>x.Sender=="daniel")).CorrelationId);
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

}
