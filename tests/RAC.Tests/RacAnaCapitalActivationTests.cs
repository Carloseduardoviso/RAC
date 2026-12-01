using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RAC.Api;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;
public sealed class RacAnaCapitalActivationTests
{
    [Fact]
    public async Task WorkerRunsThreeRealTimedCyclesInIsolatedSql()
    {
        if(!OperatingSystem.IsWindows()) return;
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_WORKER_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True";
        var services=new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        services.AddSingleton<RebecaNewsCalendar>();
        services.AddRacAnaAdvisory(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Specialists:AnaAdvisory:Enabled"]="true",["Specialists:AnaAdvisory:PersistedCapitalReviewEnabled"]="true"}).Build());
        await using var provider=services.BuildServiceProvider();
        var factory=provider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        await using var db=await factory.CreateDbContextAsync();
        var completed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var observations=new System.Collections.Concurrent.ConcurrentQueue<DateTimeOffset>();
        var cycle=provider.GetRequiredService<RacAnaAdvisoryCycle>();
        using var worker=new RacAnaAdvisoryWorker(async (now,age,ct)=>{
            var result=await cycle.RunAsync(now,age,ct);
            if(result.Status!="RISK_REVIEW_REQUIRED" || result.TradingAuthorized) throw new InvalidOperationException("Unsafe advisory");
            observations.Enqueue(now);
            if(observations.Count>=3) completed.TrySetResult(true);
            return result;
        },Microsoft.Extensions.Logging.Abstractions.NullLogger<RacAnaAdvisoryWorker>.Instance);
        try
        {
            await db.Database.MigrateAsync();
            await worker.StartAsync(default);
            await completed.Task.WaitAsync(TimeSpan.FromMinutes(4));
            await worker.StopAsync(default);
            var times=observations.ToArray();
            Assert.True(times[2]-times[0]>=TimeSpan.FromSeconds(115));
            Assert.Single(await db.AnaAdvisories.ToListAsync());
            Assert.False(await db.PaperAccounts.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
            Assert.False(await db.AgentTasks.AnyAsync());
        }
        finally { await worker.StopAsync(default); await db.Database.EnsureDeletedAsync(); }
    }
    [Fact]
    public async Task WorkerRecoversAfterFailedCycleWithoutAuthorizingTrading()
    {
        if(!OperatingSystem.IsWindows()) return;
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_RECOVERY_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True";
        var services=new ServiceCollection(); services.AddLogging();
        services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        services.AddSingleton<RebecaNewsCalendar>();
        services.AddRacAnaAdvisory(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Specialists:AnaAdvisory:Enabled"]="true",["Specialists:AnaAdvisory:PersistedCapitalReviewEnabled"]="true"}).Build());
        await using var provider=services.BuildServiceProvider();
        var factory=provider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        await using var db=await factory.CreateDbContextAsync();
        var cycle=provider.GetRequiredService<RacAnaAdvisoryCycle>();
        var failed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered=new TaskCompletionSource<RacAnaAdvisoryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls=0;
        using var worker=new RacAnaAdvisoryWorker(async (now,age,ct)=>{
            if(Interlocked.Increment(ref calls)==1){failed.TrySetResult(true);throw new InvalidOperationException("Injected transient failure");}
            var result=await cycle.RunAsync(now,age,ct); recovered.TrySetResult(result); return result;
        },Microsoft.Extensions.Logging.Abstractions.NullLogger<RacAnaAdvisoryWorker>.Instance);
        try {
            await db.Database.MigrateAsync(); await worker.StartAsync(default);
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(await db.AnaAdvisories.AnyAsync());
            var result=await recovered.Task.WaitAsync(TimeSpan.FromMinutes(2));
            await worker.StopAsync(default);
            Assert.Equal(2,calls); Assert.Equal("RISK_REVIEW_REQUIRED",result.Status); Assert.False(result.TradingAuthorized);
            Assert.Single(await db.AnaAdvisories.ToListAsync());
            Assert.False(await db.PaperAccounts.AnyAsync()); Assert.False(await db.TestnetOrders.AnyAsync()); Assert.False(await db.AgentTasks.AnyAsync());
        } finally { await worker.StopAsync(default); await db.Database.EnsureDeletedAsync(); }
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitConfigurationControlsIsolatedCycle(bool enabled)
    {
        if(!OperatingSystem.IsWindows()) return;
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_ACTIVATION_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True";
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["Specialists:AnaAdvisory:Enabled"]="true",
            ["Specialists:AnaAdvisory:PersistedCapitalReviewEnabled"]=enabled.ToString()
        }).Build();
        var services=new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        services.AddSingleton<RebecaNewsCalendar>();
        services.AddRacAnaAdvisory(config);
        await using var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateOnBuild=true,ValidateScopes=true});
        var factory=provider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        await using var db=await factory.CreateDbContextAsync();
        try
        {
            await db.Database.MigrateAsync();
            Assert.Single(provider.GetServices<IHostedService>());
            Assert.Null(provider.GetService<CarlosReviewRequestBatch>());
            Assert.Null(provider.GetService<RacAnaReviewRequestStore>());
            var cycle=provider.GetRequiredService<RacAnaAdvisoryCycle>(); var now=DateTimeOffset.UtcNow; var result=await cycle.RunAsync(now,TimeSpan.FromMinutes(15),default); for(var i=1;i<3;i++) { var next=await cycle.RunAsync(now.AddMinutes(i),TimeSpan.FromMinutes(15),default); Assert.Equal(RacAnaAdvisoryFingerprint.Compute(result),RacAnaAdvisoryFingerprint.Compute(next)); Assert.False(next.TradingAuthorized); }
            Assert.Equal(enabled,result.Reasons.Contains("CAPITAL:NO_CARLOS_REPORT"));
            Assert.False(result.TradingAuthorized); if(enabled) { Assert.Equal("RISK_REVIEW_REQUIRED",result.Status); Assert.Contains("CAPITAL:CURRENT_HEALTH_REVIEW_REQUIRED",result.Reasons); }
            Assert.Single(await db.AnaAdvisories.ToListAsync());
            Assert.False(await db.AgentTasks.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
            Assert.False(await db.PaperAccounts.AnyAsync());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
