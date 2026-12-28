using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using Xunit.Abstractions;

namespace RAC.Tests;

public sealed class RacAnaCapitalSustainedCycleSqlTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_three_minute_cycles_preserve_ledger_and_expire_old_cited_evidence(bool realTime)
    {
        if(!OperatingSystem.IsWindows()) return;
        var connection = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_STAGE09_CAPITAL_" +
            Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True;Pooling=False";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["Specialists:AnaAdvisory:Enabled"]="true",
            ["Specialists:AnaAdvisory:PersistedCapitalReviewEnabled"]="true",
            ["Specialists:AnaAdvisory:ReviewRequestsEnabled"]="false",
            ["Specialists:AnaAdvisory:CarlosBatchEnabled"]="false"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<RacDbContext>(o => o.UseSqlServer(connection));
        services.AddSingleton<RebecaNewsCalendar>();
        services.AddRacAnaAdvisory(configuration);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions{ValidateOnBuild=true,ValidateScopes=true});
        var factory = provider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        var initial = DateTimeOffset.UtcNow;
        var age = TimeSpan.FromMinutes(15);
        var reportTime = initial.AddMinutes(-14);
        var clock = new MinuteClock(initial);
        var completed = Channel.CreateUnbounded<(DateTimeOffset Now, TimeSpan Age, RacAnaAdvisoryResult Result)>();
        var cycle = provider.GetRequiredService<RacAnaAdvisoryCycle>();
        using var worker = new RacAnaAdvisoryWorker(async (now,window,ct) =>
        {
            var result = await cycle.RunAsync(now,window,ct);
            completed.Writer.TryWrite((now,window,result));
            return result;
        },NullLogger<RacAnaAdvisoryWorker>.Instance,realTime?TimeProvider.System:clock);
        using var timeout = new CancellationTokenSource();
        try
        {
            await using (var db = factory.CreateDbContext())
            {
                await db.Database.MigrateAsync();
                // Real-clock evidence dates begin after migration preparation.
                if(realTime)
                {
                    initial=DateTimeOffset.UtcNow;
                    reportTime=initial.AddMinutes(-13.5);
                }
                db.PaperAccounts.Add(new PaperAccount { CashBrl=80m,TotalContributionsBrl=100m,LastEquityBrl=100m,
                    Running=true,RiskLocked=false,UpdatedUtc=reportTime,LastCycleUtc=reportTime });
                db.PaperPositions.Add(new PaperPosition {Symbol="BTCUSDT",Quantity=1m,EntryPriceBrl=20m,
                    LastPriceBrl=20m,StopPriceBrl=19m,OpenedUtc=reportTime,SignalClosedUtc=reportTime});
                db.PaperFills.Add(new PaperFill {Symbol="BTCUSDT",Quantity=1m,PriceBrl=20m,Side="BUY",
                    Reason="SYNTHETIC_STAGE09",ExecutedUtc=reportTime,SignalClosedUtc=reportTime});
                db.RiskLocks.Add(new RiskLock {Reason="SYNTHETIC_PERSISTED_SIMULATION_LOCK",CreatedUtc=reportTime});
                await db.SaveChangesAsync();
            }
            Assert.Single(provider.GetServices<IHostedService>());
            Assert.Null(provider.GetService<CarlosReviewRequestBatch>());
            Assert.Null(provider.GetService<RacAnaReviewRequestStore>());
            var reader = provider.GetRequiredService<RafaelCapitalReader>();
            var messages = provider.GetRequiredService<RacAgentMessageStore>();
            var rafael = RafaelFinancialReport.Create(Guid.NewGuid(),reportTime,await reader.ReadAsync(default),
                new(30m,40m,15m),age,.01m);
            var carlos = CarlosFinancialAdvisoryReport.Create(Guid.NewGuid(),
                new CarlosFinancialEvidenceResult("HUMAN_REVIEW_REQUIRED",[rafael.Id],["HUMAN_REVIEW_REQUIRED"]),
                initial.AddMinutes(realTime?-12:-13));
            var future = CarlosFinancialAdvisoryReport.Create(Guid.NewGuid(),
                new CarlosFinancialEvidenceResult("HUMAN_REVIEW_REQUIRED",[rafael.Id],["HUMAN_REVIEW_REQUIRED"]),
                initial.AddMinutes(20));
            await messages.SaveAsync(rafael,default);
            await messages.SaveAsync(carlos,default);
            await messages.SaveAsync(future,default);
            var before = await FinancialState(factory);
            timeout.CancelAfter(TimeSpan.FromMinutes(realTime?4:2));
            await worker.StartAsync(timeout.Token);
            var first = await completed.Reader.ReadAsync(timeout.Token);
            if(!realTime) clock.AdvanceMinute();
            var second = await completed.Reader.ReadAsync(timeout.Token);
            if(!realTime) clock.AdvanceMinute();
            var third = await completed.Reader.ReadAsync(timeout.Token);
            await worker.StopAsync(timeout.Token);

            var observations = new[] {first,second,third};
            for (var i=0;i<observations.Length;i++)
            {
                if(!realTime) Assert.Equal(initial.AddMinutes(i),observations[i].Now);
                else if(i>0) Assert.InRange((observations[i].Now-observations[i-1].Now).TotalSeconds,55,75);
                Assert.Equal(age,observations[i].Age);
                Assert.False(observations[i].Result.TradingAuthorized);
                Assert.Contains(carlos.Id,observations[i].Result.EvidenceIds);
                Assert.DoesNotContain(future.Id,observations[i].Result.EvidenceIds);
            }
            Assert.Contains("CAPITAL:PERSISTED_EVIDENCE_MATCHED",first.Result.Reasons);
            Assert.Contains("CAPITAL:PERSISTED_EVIDENCE_MATCHED",second.Result.Reasons);
            Assert.Equal(RacAnaAdvisoryFingerprint.Compute(first.Result),RacAnaAdvisoryFingerprint.Compute(second.Result));
            Assert.Equal("RISK_REVIEW_REQUIRED",third.Result.Status);
            Assert.Contains("CAPITAL:RAFAEL_EVIDENCE_EXPIRED",third.Result.Reasons);
            Assert.Contains("CAPITAL:CURRENT_HEALTH_REVIEW_REQUIRED",third.Result.Reasons);
            Assert.DoesNotContain("CAPITAL:PERSISTED_EVIDENCE_MATCHED",third.Result.Reasons);
            Assert.NotEqual(RacAnaAdvisoryFingerprint.Compute(second.Result),RacAnaAdvisoryFingerprint.Compute(third.Result));
            Assert.Equal(before,await FinancialState(factory));
            await using var verify = factory.CreateDbContext();
            Assert.Equal(2,await verify.AnaAdvisories.CountAsync());
            Assert.Empty(await verify.AgentTasks.ToArrayAsync());
            Assert.Empty(await verify.Orders.ToArrayAsync());
            Assert.Empty(await verify.TestnetOrders.ToArrayAsync());
            var elapsed=(third.Now-first.Now).TotalSeconds;
            if(realTime) Assert.InRange(elapsed,110,150);
            output.WriteLine($"ISOLATED_ANA_CAPITAL_CYCLE_OK cycles=3 timing={(realTime?"wallclock":"virtual")} elapsed_seconds={elapsed:F2} window_minutes=15 duplicate_rows=0 advisories=2 expired_rafael_rejected=true future_carlos_excluded=true financial_state_unchanged=true");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            await using var db = factory.CreateDbContext();
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static async Task<string> FinancialState(IDbContextFactory<RacDbContext> factory)
    {
        await using var db = factory.CreateDbContext();
        return JsonSerializer.Serialize(new {
            Accounts=await db.PaperAccounts.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            PaperPositions=await db.PaperPositions.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            Fills=await db.PaperFills.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            RiskLocks=await db.RiskLocks.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            Orders=await db.Orders.AsNoTracking().CountAsync(),
            TestnetOrders=await db.TestnetOrders.AsNoTracking().CountAsync(),
            Positions=await db.Positions.AsNoTracking().CountAsync(),
            Executions=await db.Executions.AsNoTracking().CountAsync(),
            AgentTasks=await db.AgentTasks.AsNoTracking().CountAsync(),
            Messages=await db.AgentMessages.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync()
        });
    }

    private sealed class MinuteClock(DateTimeOffset current) : TimeProvider
    {
        private readonly object gate = new();
        private DateTimeOffset now = current;
        private ManualTimer? timer;
        public override DateTimeOffset GetUtcNow() { lock(gate) return now; }
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
        {
            Assert.Equal(TimeSpan.FromMinutes(1),dueTime);
            Assert.Equal(TimeSpan.FromMinutes(1),period);
            lock(gate) return timer = new ManualTimer(callback,state);
        }
        public void AdvanceMinute()
        {
            ManualTimer active;
            lock(gate) { now=now.AddMinutes(1); active=timer??throw new InvalidOperationException("Timer not ready"); }
            active.Fire();
        }
        private sealed class ManualTimer(TimerCallback callback,object? state) : ITimer
        {
            private int disposed;
            public void Fire() { if(Volatile.Read(ref disposed)==0) callback(state); }
            public bool Change(TimeSpan dueTime,TimeSpan period) => Volatile.Read(ref disposed)==0;
            public void Dispose() => Interlocked.Exchange(ref disposed,1);
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
