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
