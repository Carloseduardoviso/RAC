using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api.Services;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class PaperExecutionCaptureSqlTests
{
    [Fact]
    public async Task Captures_actual_virtual_buy_sell_and_monitor_from_predeclared_inputs()
    {
        if(!OperatingSystem.IsWindows())return;
        var database="RAC_PAPER_LINEAGE_TEST_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+database+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            var now=DateTimeOffset.UtcNow;
            await using(var seed=new RacDbContext(options))
            {
                await seed.Database.EnsureCreatedAsync();
                seed.PaperAccounts.Add(new PaperAccount {Id=1,Running=false,NextContributionUtc=now.AddDays(30)});
                seed.TestnetExecutionStates.Add(new TestnetExecutionState {Id=1,Enabled=false});
                for(var i=40;i>=1;i--)
                {
                    var open=now.AddMinutes(-i-1);var index=40-i;
                    var close=104m+(index/2)*.05m+(index%2==1?.15m:0m);
                    seed.MarketCandles.Add(new MarketCandle {Symbol="BTCUSDT",Interval="1m",OpenUtc=open,CloseUtc=open.AddMinutes(1),
                        Open=close,High=close+.1m,Low=close-.1m,Close=close,Volume=1m,Trades=1});
                }
                await seed.SaveChangesAsync();
            }
            string Body(string price)=>"[{\"symbol\":\"USDTBRL\",\"price\":\"1\"},{\"symbol\":\"BTCUSDT\",\"price\":\""+price+"\"}]";
            var bodies=new[]{Body("105"),Body("110")};
            using var synthetic=new SyntheticPrices(bodies);
            using var http=new HttpClient(synthetic){BaseAddress=new Uri("https://data-api.binance.vision/")};
            var paper=new RacPaperTradingService(factory,new BinancePortfolioPricesClient(http),
                NullLogger<RacPaperTradingService>.Instance,minimumNetProfitPct:2m);
            var monitor=new RacPaperMonitoringService(factory,paper,NullLogger<RacPaperMonitoringService>.Instance);
            await paper.SetRunningAsync(true,"synthetic-lineage-capture",default);
            var initial=await Read(options);
            Assert.Empty(initial.Fills);Assert.Empty(initial.Positions);Assert.Empty(initial.Monitors);
            var artifact=ArtifactDigest();
            var risk=RiskDigest();
            var candles=await Candles(options);
            var inputs=bodies.Select(body=>PaperExecutionCapture.InputDigest(candles,body)).ToArray();
            var started=DateTimeOffset.UtcNow;
            var manifest=PaperExecutionCapture.Begin(Guid.NewGuid(),RacStrategyEvaluator.Version,artifact,risk,started,initial,inputs);
            var firstBefore=await Read(options);
            Assert.Equal(inputs[0],PaperExecutionCapture.InputDigest(await Candles(options),bodies[0]));
            await paper.RunCycleAsync(default);
            var firstAfter=await Read(options);
            var first=PaperExecutionCapture.Seal(manifest,null,0,inputs[0],firstBefore,firstAfter,DateTimeOffset.UtcNow);
            Assert.Equal("BUY",Assert.Single(firstAfter.Fills).Side);
            Assert.Single(firstAfter.Positions);
            var secondBefore=await Read(options);
            Assert.Equal(inputs[1],PaperExecutionCapture.InputDigest(await Candles(options),bodies[1]));
            await paper.RunCycleAsync(default);
            await monitor.ObserveAsync(default);
            var secondAfter=await Read(options);
            var second=PaperExecutionCapture.Seal(manifest,first,1,inputs[1],secondBefore,secondAfter,DateTimeOffset.UtcNow);
            Assert.Equal(2,synthetic.Calls);
            Assert.Equal(new[]{"BUY","SELL"},secondAfter.Fills.OrderBy(x=>x.Id).Select(x=>x.Side));
            Assert.Empty(secondAfter.Positions);
            Assert.Single(secondAfter.Monitors);
            Assert.Equal("RECONCILED_CLOSED_TRADES",PaperLedgerAssessment.Evaluate(secondAfter.Fills,secondAfter.Positions).Status);
            Assert.True(secondAfter.Fills.Single(x=>x.Side=="SELL").RealizedPnlBrl>0m);
            Assert.Equal(0,secondAfter.OrderCount);Assert.Equal(0,secondAfter.TestnetOrderCount);Assert.False(secondAfter.TestnetEnabled);
            var raw=new[]{new PaperExecutionCapture.Proof(first,firstBefore,firstAfter),new PaperExecutionCapture.Proof(second,secondBefore,secondAfter)};
            var result=PaperExecutionCapture.Verify(manifest,RacStrategyEvaluator.Version,artifact,risk,inputs,raw);
            Assert.Equal("CAPTURE_CONSISTENT_REVIEW_REQUIRED",result.Status);
            Assert.False(result.Homologated);Assert.False(result.OrderPlacementEnabled);Assert.False(result.IndependentEvidenceAuthenticated);
            Assert.Equal("CAPTURE_INCONSISTENT",PaperExecutionCapture.Verify(manifest,"changed-version",artifact,risk,inputs,raw).Status);
            Assert.Equal("CAPTURE_INCONSISTENT",PaperExecutionCapture.Verify(manifest,RacStrategyEvaluator.Version,artifact,new string('D',64),inputs,raw).Status);
            Assert.Equal("CAPTURE_INCONSISTENT",PaperExecutionCapture.Verify(manifest,RacStrategyEvaluator.Version,artifact,risk,inputs,[raw[0]]).Status);
            secondAfter.Fills.Single(x=>x.Side=="SELL").FeeBrl+=1m;
            Assert.Equal("CAPTURE_INCONSISTENT",PaperExecutionCapture.Verify(manifest,RacStrategyEvaluator.Version,artifact,risk,inputs,raw).Status);
            // Isolated actual risk lock cannot yield a healthy capture (no operational action).
            await paper.HaltAsync("synthetic risk evidence",default);
            var locked=await Read(options);
            Assert.True(locked.Account.RiskLocked);Assert.False(locked.Account.Running);
            Assert.Throws<InvalidOperationException>(()=>PaperExecutionCapture.Begin(Guid.NewGuid(),RacStrategyEvaluator.Version,artifact,risk,DateTimeOffset.UtcNow,locked,inputs));
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public void Noop_cycle_is_not_an_execution_capture_and_risk_locked_exit_remains_blocked()
    {
        var now=new DateTimeOffset(2026,12,22,20,0,0,TimeSpan.Zero);
        var artifact=new string('A',64);var risk=new string('B',64);var inputs=new[]{new string('C',64)};
        var initial=new PaperExecutionCapture.Snapshot(new PaperAccount{Id=1,Running=true,UpdatedUtc=now},
            [],[],[],[],0,0,false);
        var manifest=PaperExecutionCapture.Begin(Guid.NewGuid(),RacStrategyEvaluator.Version,artifact,risk,now,initial,inputs);
        Assert.Throws<InvalidOperationException>(()=>PaperExecutionCapture.Seal(manifest,null,0,inputs[0],initial,initial,now.AddSeconds(1)));
        var locked=initial with {Account=new PaperAccount{Id=1,Running=false,RiskLocked=true,UpdatedUtc=now.AddSeconds(1)}};
        var frame=PaperExecutionCapture.Seal(manifest,null,0,inputs[0],initial,locked,now.AddSeconds(2));
        var assessment=PaperExecutionCapture.Verify(manifest,RacStrategyEvaluator.Version,artifact,risk,inputs,[new(frame,initial,locked)]);
        Assert.Equal("CAPTURE_CONSISTENT_RISK_BLOCKED",assessment.Status);
        Assert.False(assessment.Homologated);Assert.False(assessment.OrderPlacementEnabled);
    }
    private static async Task<PaperExecutionCapture.Snapshot> Read(DbContextOptions<RacDbContext> options)
    {
        await using var db=new RacDbContext(options);
        return new(await db.PaperAccounts.AsNoTracking().SingleAsync(),
            await db.PaperFills.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            await db.PaperPositions.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            await db.PaperMonitorSamples.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            await db.PaperDecisionAudits.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            await db.Orders.CountAsync(),await db.TestnetOrders.CountAsync(),await db.TestnetExecutionStates.AnyAsync(x=>x.Enabled));
    }
    private static async Task<MarketCandlePoint[]> Candles(DbContextOptions<RacDbContext> options)
    {
        await using var db=new RacDbContext(options);
        return await db.MarketCandles.AsNoTracking().OrderBy(x=>x.OpenUtc).Select(x=>new MarketCandlePoint(
            x.Symbol,x.OpenUtc,x.CloseUtc,x.Open,x.High,x.Low,x.Close,x.Volume,x.QuoteVolume,x.Trades)).ToArrayAsync();
    }
    private static string ArtifactDigest()
    {
        var hashes=new[]{typeof(RacPaperTradingService).Assembly,typeof(RacStrategyEvaluator).Assembly,
            typeof(PaperFill).Assembly,typeof(BinancePortfolioPricesClient).Assembly}.Distinct().OrderBy(x=>x.GetName().Name,StringComparer.Ordinal)
            .Select(a=>new {Name=a.GetName().Name,Sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location)))}).ToArray();
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(hashes)));
    }
    private static string RiskDigest()=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
        PaperRisk.StartingCapitalBrl,PaperRisk.MonthlyVirtualContributionBrl,PaperRisk.MaxRiskPerTradePct,
        PaperRisk.DailyLossLimitPct,PaperRisk.MaxDrawdownPct,PaperRisk.MaxPositionPct,PaperRisk.MaxTotalExposurePct,
        PaperRisk.MaxOpenPositions,PaperRisk.MaxEntriesPerDay,PaperRisk.FeePercentPerSide,PaperRisk.SlippagePercentPerSide,
        PaperRisk.ReinvestmentPercent,MinimumNetProfitPct=2m,Mode="SYNTHETIC_PAPER_ONLY"
    })));
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }
    private sealed class SyntheticPrices(string[] bodies):HttpMessageHandler
    {
        public int Calls{get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("/api/v3/ticker/price",request.RequestUri!.AbsolutePath);
            Assert.True(Calls<bodies.Length);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(bodies[Calls++],Encoding.UTF8,"application/json")});
        }
    }
}
