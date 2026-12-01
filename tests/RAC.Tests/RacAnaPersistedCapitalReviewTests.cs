using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAnaPersistedCapitalReviewTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Theory]
    [InlineData("false","true",false)]
    [InlineData("true",null,false)]
    [InlineData("true","false",false)]
    [InlineData("true","true",true)]
    public void CapitalAuditIsIndependentOptIn(string enabled,string? capital,bool expected)
    {
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string,string?>{
                ["Specialists:AnaAdvisory:Enabled"]=enabled,
                ["Specialists:AnaAdvisory:PersistedCapitalReviewEnabled"]=capital
            }).Build();
        var services=new ServiceCollection();
        services.AddRacAnaAdvisory(configuration);
        Assert.Equal(expected,services.Any(x=>x.ServiceType==typeof(RacAnaPersistedCapitalReview)));
    }

    [Fact]
    public async Task AuditsSqlCapitalWithoutChangingRiskOrSendingOrders()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ANA_CAPITAL_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.PaperAccounts.Add(new PaperAccount{
                    CashBrl=100m,TotalContributionsBrl=100m,LastEquityBrl=100m,
                    RiskLocked=true,Running=false,UpdatedUtc=DateTimeOffset.UtcNow,
                    LastCycleUtc=DateTimeOffset.UtcNow});
                await db.SaveChangesAsync();
            }
            var now=DateTimeOffset.UtcNow;
            var messages=new RacAgentMessageStore(factory);
            var task=Guid.NewGuid();
            var stored=await new RafaelCapitalReader(factory).ReadAsync(default);
            var report=RafaelFinancialReport.Create(task,now,stored,new(30m,40m,15m),TimeSpan.FromMinutes(5),.01m);
            Assert.True(await messages.SaveAsync(report,default));
            var financial=new CarlosFinancialEvidenceResult("RISK_LOCKED",[report.Id],["RISK_LOCKED"]);
            var root=CarlosFinancialAdvisoryReport.Create(Guid.NewGuid(),financial,now);
            Assert.True(await messages.SaveAsync(root,default));
            var review=new RacAnaPersistedCapitalReview(factory,new RafaelCapitalReader(factory));
            var initial=new RacAnaAdvisoryResult("HUMAN_REVIEW_REQUIRED",["BASE"],[root.Id,report.Id]);
            var verified=await review.ReviewAsync(initial,now,TimeSpan.FromMinutes(5),default);
            Assert.Equal("RISK_REVIEW_REQUIRED",verified.Status);
            Assert.Contains("CAPITAL:PERSISTED_EVIDENCE_MISMATCH",verified.Reasons);
            Assert.False(verified.TradingAuthorized);
            var repeated=await review.ReviewAsync(initial,now,TimeSpan.FromMinutes(5),default);
            Assert.Equal(verified.Reasons.ToArray(),repeated.Reasons.ToArray());
            await using var check=new RacDbContext(options);
            Assert.True((await check.PaperAccounts.SingleAsync()).RiskLocked);
            Assert.False(await check.TestnetOrders.AnyAsync());
            Assert.Equal(2,await check.AgentMessages.CountAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
