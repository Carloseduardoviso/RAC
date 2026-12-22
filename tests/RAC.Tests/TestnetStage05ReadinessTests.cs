using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class TestnetStage05ReadinessTests
{
    [Fact]
    public void Configuration_credentials_and_healthy_paper_never_imply_release_approval()
    {
        var now = DateTimeOffset.UtcNow;
        var state = new TestnetExecutionState { Enabled = true };
        var paper = new PaperAccount { Running = true, LastCycleUtc = now };
        var result = TestnetStage05Readiness.Evaluate(state, paper, now, true, true, true, 1);

        Assert.Equal("MOCK_ONLY", result.DevelopmentScope);
        Assert.Equal("PENDING_SEPARATE_AUTHORIZATION", result.OrderHomologation);
        Assert.Equal("PENDING_EXTERNAL_EVIDENCE", result.SustainedHomologation);
        Assert.Equal("PENDING_INDEPENDENT_APPROVAL", result.FinalApproval);
        Assert.False(result.TestnetSubmissionAuthorized);
        Assert.False(result.RealOrdersAuthorized);
        Assert.Contains("SOURCE_RELEASE_GATE_BLOCKED", result.Blockers);
        Assert.Contains("TESTNET_STATE_ENABLED", result.Blockers);
        Assert.Contains("REAL_ORDER_CONFIGURATION_PRESENT", result.Blockers);
        Assert.Contains("UNSETTLED_ORDERS_PRESENT", result.Blockers);
    }

    [Fact]
    public async Task Repeated_cycles_and_restart_never_submit_external_orders()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_STAGE05_GUARD_" +
                Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True")
            .Options;
        var root = Directory.CreateTempSubdirectory("rac-stage05-test-");
        var factory = new Factory(options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TestnetOrdersEnabled"] = "true", ["RealOrdersEnabled"] = "true"
        }).Build();
        try
        {
            await using (var seed = new RacDbContext(options))
            {
                await seed.Database.EnsureCreatedAsync();
                seed.PaperAccounts.Add(new PaperAccount
                    { Id = 1, Running = true, LastCycleUtc = DateTimeOffset.UtcNow });
                seed.TestnetExecutionStates.Add(new TestnetExecutionState { Id = 1, Enabled = true });
                seed.PaperFills.Add(new PaperFill
                {
                    Symbol = "BTCUSDT", Side = "BUY", Reason = "synthetic",
                    Quantity = 0.1m, PriceBrl = 100m, FeeBrl = 0.01m,
                    ExecutedUtc = DateTimeOffset.UtcNow, SignalClosedUtc = DateTimeOffset.UtcNow.AddMinutes(-1)
                });
                await seed.SaveChangesAsync();
            }

            using var network = new ForbiddenNetwork();
            using var http = new HttpClient(network) { BaseAddress = new Uri("https://testnet.binance.vision/") };
            var store = new BinanceTestnetCredentialStore(Path.Combine(root.FullName, "credentials"));
            var client = new BinanceTestnetOrderClient(http, store);
            RacTestnetExecutor Make() => new(factory, client, NullLogger<RacTestnetExecutor>.Instance, config);

            var executor = Make();
            var status = await executor.StatusAsync(default); // startup must disarm a stale enabled state
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(status)))
            {
                var rootJson = doc.RootElement;
                Assert.False(rootJson.GetProperty("enabled").GetBoolean());
                Assert.False(rootJson.GetProperty("submissionAuthorized").GetBoolean());
                var readiness = rootJson.GetProperty("stage05Readiness");
                Assert.Equal("MOCK_ONLY", readiness.GetProperty("DevelopmentScope").GetString());
                Assert.False(readiness.GetProperty("TestnetSubmissionAuthorized").GetBoolean());
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => executor.SetEnabledAsync(true, default));

            for (var i = 0; i < 60; i++)
            {
                if (i % 10 == 0)
                {
                    // Represents a stale legacy flag, in the disposable database ONLY.
                    await using var legacy = new RacDbContext(options);
                    await legacy.TestnetExecutionStates.ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, true));
                }
                if (i == 30) executor = Make(); // restart must disarm again
                await executor.CycleAsync(default);
                await using var inspect = new RacDbContext(options);
                Assert.False((await inspect.TestnetExecutionStates.SingleAsync()).Enabled);
            }

            await using var final = new RacDbContext(options);
            Assert.True((await final.PaperAccounts.SingleAsync()).Running);
            Assert.Single(await final.PaperFills.ToListAsync());
            Assert.Empty(await final.TestnetOrders.ToListAsync());
            Assert.Empty(await final.Orders.ToListAsync());
            Assert.Equal(0, network.Attempts);
        }
        finally
        {
            root.Delete(true);
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    private sealed class ForbiddenNetwork : HttpMessageHandler
    {
        public int Attempts { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Attempts++;
            throw new InvalidOperationException("No external network in stage 05 rehearsal.");
        }
    }
}