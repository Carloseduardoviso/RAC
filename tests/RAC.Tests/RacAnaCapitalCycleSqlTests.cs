using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAnaCapitalCycleSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    private sealed class ChangingFactory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        private int calls;
        public RacDbContext CreateDbContext()
        {
            if(Interlocked.Increment(ref calls)==2)
            {
                using var update=new RacDbContext(options);
                var account=update.PaperAccounts.Single();
                account.CashBrl=90m; account.LastEquityBrl=90m;
                update.SaveChanges();
            }
            return new RacDbContext(options);
        }
    }
    [Theory]
    [InlineData("matched")]
    [InlineData("changed")]
    [InlineData("missing")]
    public async Task CyclePersistsCapitalFindingsIdempotently(string scenario)
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_CAPITAL_CYCLE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        var now=DateTimeOffset.UtcNow;
        var age=TimeSpan.FromMinutes(5);
        try
        {
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.PaperAccounts.Add(new PaperAccount{CashBrl=100m,TotalContributionsBrl=100m,
                    LastEquityBrl=100m,Running=true,RiskLocked=false,
                    UpdatedUtc=now,LastCycleUtc=now});
                await db.SaveChangesAsync();
            }
            var reader=new RafaelCapitalReader(factory);
            var messages=new RacAgentMessageStore(factory);
            var report=RafaelFinancialReport.Create(Guid.NewGuid(),now,await reader.ReadAsync(default),
                new(30m,40m,15m),age,.01m);
            if(scenario!="missing") await messages.SaveAsync(report,default);
            var financial=CarlosFinancialAdvisoryReport.Create(Guid.NewGuid(),
                new CarlosFinancialEvidenceResult("HUMAN_REVIEW_REQUIRED",[report.Id],["HUMAN_REVIEW_REQUIRED"]),now);
            await messages.SaveAsync(financial,default);
            if(scenario=="changed")
            {
                await using var db=new RacDbContext(options);
                var account=await db.PaperAccounts.SingleAsync();
                account.CashBrl=90m;
                account.LastEquityBrl=90m;
                await db.SaveChangesAsync();
            }
            var cycle=new RacAnaAdvisoryCycle(new RacAnaRecentReview(factory),new RacAnaAdvisoryStore(factory),
                capital:new RacAnaPersistedCapitalReview(factory,reader));
            var first=await cycle.RunAsync(now,age,default);
            var second=await cycle.RunAsync(now,age,default);
            var expected=scenario switch {
                "matched"=>"CAPITAL:PERSISTED_EVIDENCE_MATCHED",
                "changed"=>"CAPITAL:PERSISTED_EVIDENCE_MISMATCH",
                _=>"CAPITAL:RAFAEL_EVIDENCE_MISSING_OR_AMBIGUOUS"};
            Assert.Contains(expected,first.Reasons);
            if(scenario!="matched") Assert.Equal("RISK_REVIEW_REQUIRED",first.Status);
            Assert.False(first.TradingAuthorized);
            Assert.Equal(RacAnaAdvisoryFingerprint.Compute(first),RacAnaAdvisoryFingerprint.Compute(second));
            await using var check=new RacDbContext(options);
            Assert.Single(await check.AnaAdvisories.ToListAsync());
            Assert.Equal(scenario=="changed"?90m:100m,(await check.PaperAccounts.SingleAsync()).CashBrl);
            Assert.False(await check.TestnetOrders.AnyAsync());
            if(scenario=="changed")
            {
                var later=now.AddMinutes(6);
                await using(var update=new RacDbContext(options))
                {
                    var account=await update.PaperAccounts.SingleAsync();
                    account.UpdatedUtc=later;
                    account.LastCycleUtc=later;
                    await update.SaveChangesAsync();
                }
                var fresh=RafaelFinancialReport.Create(Guid.NewGuid(),later,await reader.ReadAsync(default),new(30m,40m,15m),age,.01m);
                await messages.SaveAsync(fresh,default);
                await messages.SaveAsync(CarlosFinancialAdvisoryReport.Create(Guid.NewGuid(),new CarlosFinancialEvidenceResult("HUMAN_REVIEW_REQUIRED",[fresh.Id],["HUMAN_REVIEW_REQUIRED"]),later),default);
                var recovered=await cycle.RunAsync(later,age,default);
                Assert.Contains("CAPITAL:PERSISTED_EVIDENCE_MATCHED",recovered.Reasons);
                Assert.DoesNotContain("CAPITAL:PERSISTED_EVIDENCE_MISMATCH",recovered.Reasons);
                Assert.False(recovered.TradingAuthorized);
                Assert.Equal(2,await check.AnaAdvisories.CountAsync());
                Assert.False(await check.TestnetOrders.AnyAsync());
            }
            if(scenario=="matched")
            {
                var input=await new RacAnaRecentReview(factory).ReviewAsync(now,age,default);
                var lateReport=CarlosFinancialAdvisoryReport.Create(Guid.NewGuid(),new CarlosFinancialEvidenceResult("HUMAN_REVIEW_REQUIRED",[report.Id],["HUMAN_REVIEW_REQUIRED"]),now);
                await messages.SaveAsync(lateReport,default);
                var late=await new RacAnaPersistedCapitalReview(factory,reader).ReviewAsync(input,now,age,default);
                Assert.Equal("RISK_REVIEW_REQUIRED",late.Status);
                Assert.Contains("CAPITAL:CARLOS_EVIDENCE_NOT_IN_ADVISORY",late.Reasons);
                Assert.False(late.TradingAuthorized);
                var refreshed=await new RacAnaRecentReview(factory).ReviewAsync(now,age,default);
                var consistent=await new RacAnaPersistedCapitalReview(factory,reader).ReviewAsync(refreshed,now,age,default);
                Assert.DoesNotContain("CAPITAL:CARLOS_EVIDENCE_NOT_IN_ADVISORY",consistent.Reasons);
                Assert.False(consistent.TradingAuthorized);
                var drift=await new RacAnaPersistedCapitalReview(factory,new RafaelCapitalReader(new ChangingFactory(options))).ReviewAsync(input,now,age,default);
                Assert.Equal("RISK_REVIEW_REQUIRED",drift.Status);
                Assert.Contains("CAPITAL:SNAPSHOT_CHANGED_DURING_REVIEW",drift.Reasons);
                Assert.False(drift.TradingAuthorized);
                await using var restore=new RacDbContext(options);
                var account=await restore.PaperAccounts.SingleAsync();
                account.CashBrl=100m; account.LastEquityBrl=100m;
                await restore.SaveChangesAsync();
            }
            if(scenario=="matched")
            {
                var later=now.AddMinutes(6);
                var expired=await cycle.RunAsync(later,age,default);
                Assert.Equal("RISK_REVIEW_REQUIRED",expired.Status);
                Assert.Contains("CAPITAL:NO_CARLOS_REPORT",expired.Reasons);
                Assert.Contains("CAPITAL:CURRENT_HEALTH_REVIEW_REQUIRED",expired.Reasons);
                await using(var update=new RacDbContext(options))
                {
                    var account=await update.PaperAccounts.SingleAsync();
                    account.UpdatedUtc=later;
                    account.LastCycleUtc=later;
                    await update.SaveChangesAsync();
                }
                var fresh=RafaelFinancialReport.Create(Guid.NewGuid(),later,await reader.ReadAsync(default),new(30m,40m,15m),age,.01m);
                await messages.SaveAsync(fresh,default);
                await messages.SaveAsync(CarlosFinancialAdvisoryReport.Create(Guid.NewGuid(),new CarlosFinancialEvidenceResult("HUMAN_REVIEW_REQUIRED",[fresh.Id],["HUMAN_REVIEW_REQUIRED"]),later),default);
                var recovered=await cycle.RunAsync(later,age,default);
                Assert.Contains("CAPITAL:PERSISTED_EVIDENCE_MATCHED",recovered.Reasons);
                Assert.DoesNotContain("CAPITAL:CURRENT_HEALTH_REVIEW_REQUIRED",recovered.Reasons);
                Assert.False(recovered.TradingAuthorized);
                Assert.Equal(3,await check.AnaAdvisories.CountAsync());
                Assert.False(await check.TestnetOrders.AnyAsync());
            }
            if(scenario=="missing")
            {
                await messages.SaveAsync(report,default);
                var recovered=await cycle.RunAsync(now,age,default);
                Assert.Contains("CAPITAL:PERSISTED_EVIDENCE_MATCHED",recovered.Reasons);
                Assert.DoesNotContain("CAPITAL:RAFAEL_EVIDENCE_MISSING_OR_AMBIGUOUS",recovered.Reasons);
                Assert.False(recovered.TradingAuthorized);
                Assert.Equal(2,await check.AnaAdvisories.CountAsync());
                var repeated=await cycle.RunAsync(now,age,default);
                Assert.Equal(RacAnaAdvisoryFingerprint.Compute(recovered),RacAnaAdvisoryFingerprint.Compute(repeated));
                Assert.Equal(2,await check.AnaAdvisories.CountAsync());
                Assert.False(await check.TestnetOrders.AnyAsync());
            }
        }
        finally { await using var db=new RacDbContext(options); await db.Database.EnsureDeletedAsync(); }
    }
}
