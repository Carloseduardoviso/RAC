using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAnaCapitalRollbackSqlTests
{
    [Fact]
    public async Task Disabling_persisted_review_in_new_isolated_provider_preserves_history_and_ledger()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = "RAC_STAGE09_ROLLBACK_" + Guid.NewGuid().ToString("N");
        var connection = @"Server=(localdb)\MSSQLLocalDB;Database=" + name +
            ";Integrated Security=True;TrustServerCertificate=True;Pooling=False";
        var now = new DateTimeOffset(2026, 6, 30, 12, 0, 0, TimeSpan.Zero);
        var age = TimeSpan.FromMinutes(15);

        ServiceProvider Build(bool enabled)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContextFactory<RacDbContext>(options => options.UseSqlServer(connection));
            services.AddSingleton<RebecaNewsCalendar>();
            services.AddRacAnaAdvisory(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["Specialists:AnaAdvisory:Enabled"] = "true",
                ["Specialists:AnaAdvisory:PersistedCapitalReviewEnabled"] = enabled.ToString(),
                ["Specialists:AnaAdvisory:ReviewRequestsEnabled"] = "false",
                ["Specialists:AnaAdvisory:CarlosBatchEnabled"] = "false"
            }).Build());
            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        }

        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options;
        await using var db = new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            db.PaperAccounts.Add(new PaperAccount { CashBrl = 80m, TotalContributionsBrl = 100m,
                LastEquityBrl = 100m, Running = false, RiskLocked = true, UpdatedUtc = now, LastCycleUtc = now });
            db.RiskLocks.Add(new RiskLock { Reason = "SYNTHETIC_STAGE09_ROLLBACK", CreatedUtc = now });
            await db.SaveChangesAsync();

            string key;
            string oldReasons;
            DateTimeOffset oldCreated;
            await using (var first = Build(true))
            {
                Assert.NotNull(first.GetService<RacAnaPersistedCapitalReview>());
                var result = await first.GetRequiredService<RacAnaAdvisoryCycle>().RunAsync(now, age, default);
                Assert.False(result.TradingAuthorized);
                Assert.Contains("CAPITAL:NO_CARLOS_REPORT", result.Reasons);
                key = RacAnaAdvisoryFingerprint.Compute(result);
                var saved = await db.AnaAdvisories.AsNoTracking().SingleAsync(x => x.Fingerprint == key);
                oldReasons = saved.ReasonsJson;
                oldCreated = saved.CreatedUtc;
            }

            await using (var restored = Build(false))
            {
                Assert.Null(restored.GetService<RacAnaPersistedCapitalReview>());
                Assert.Null(restored.GetService<CarlosReviewRequestBatch>());
                Assert.Null(restored.GetService<RacAnaReviewRequestStore>());
                var cycle = restored.GetRequiredService<RacAnaAdvisoryCycle>();
                var next = await cycle.RunAsync(now.AddMinutes(1), age, default);
                Assert.False(next.TradingAuthorized);
                Assert.DoesNotContain(next.Reasons, x => x.StartsWith("CAPITAL:", StringComparison.Ordinal));
                Assert.NotEqual(key, RacAnaAdvisoryFingerprint.Compute(next));
                var repeated = await cycle.RunAsync(now.AddMinutes(2), age, default);
                Assert.Equal(RacAnaAdvisoryFingerprint.Compute(next), RacAnaAdvisoryFingerprint.Compute(repeated));
            }

            var previous = await db.AnaAdvisories.AsNoTracking().SingleAsync(x => x.Fingerprint == key);
            Assert.Equal(oldReasons, previous.ReasonsJson);
            Assert.Equal(oldCreated, previous.CreatedUtc);
            Assert.Equal(2, await db.AnaAdvisories.CountAsync());
            var paper = await db.PaperAccounts.AsNoTracking().SingleAsync();
            Assert.Equal(80m, paper.CashBrl);
            Assert.Equal(100m, paper.TotalContributionsBrl);
            Assert.Equal(100m, paper.LastEquityBrl);
            Assert.False(paper.Running);
            Assert.True(paper.RiskLocked);
            Assert.Single(await db.RiskLocks.AsNoTracking().ToArrayAsync());
            Assert.Empty(await db.Orders.ToArrayAsync());
            Assert.Empty(await db.TestnetOrders.ToArrayAsync());
            Assert.Empty(await db.AgentTasks.ToArrayAsync());
            Assert.Empty(await db.PaperPositions.ToArrayAsync());
            Assert.Empty(await db.PaperFills.ToArrayAsync());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
