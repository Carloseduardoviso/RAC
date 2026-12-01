using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RafaelAuditedResearchAllocationTests
{
    private sealed class UnusedFactory : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => throw new InvalidOperationException("SQL unavailable");
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task MissingAuditedCohortFailsClosedWithoutAuthorizingAllocation()
    {
        var factory = new UnusedFactory();
        var clock = TimeProvider.System;
        var bridge = new RafaelAuditedResearchAllocation(
            factory, new IndependentResearchFreezeStore(factory, clock), clock);
        var row = ResearchExperimentPlan.Build(["BTCUSDT"])
            .First(x => x.Parameters.SlippagePctPerSide == .20m);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            bridge.EvaluateAsync(row, new string('A', 64),
                new RafaelCapitalSnapshot(100m, 0m, 100m, false),
                new RafaelAllocationLimits(20m, 40m, 10m),
                [new RafaelAgentEvidence("btc", 0m, 1m, true)]));
    }

    [Fact]
    public async Task InvalidFinancialInputsAreRejectedBeforeEvidenceLookup()
    {
        var factory = new UnusedFactory();
        var clock = TimeProvider.System;
        var bridge = new RafaelAuditedResearchAllocation(
            factory, new IndependentResearchFreezeStore(factory, clock), clock);
        var row = ResearchExperimentPlan.Build(["BTCUSDT"])
            .First(x => x.Parameters.SlippagePctPerSide == .20m);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            bridge.EvaluateAsync(row, new string('A', 64),
                new RafaelCapitalSnapshot(-1m, 0m, 0m, false),
                new RafaelAllocationLimits(20m, 40m, 10m),
                [new RafaelAgentEvidence("btc", 0m, 1m, true)]));
    }

    [Fact]
    public async Task PersistedAuditedReviewGatesResearchAllocationAndPreservesRiskLock()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESEARCH_ALLOC_TEST_"
                + Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory = new Factory(options);
        await using var db = factory.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            var symbols = new[] { "BTCUSDT" };
            var plan = ResearchExperimentPlan.Build(symbols);
            var engine = ResearchEngineCatalog.Current.Id;
            var initial = new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero);
            var clock = new Clock(initial);
            var historical = plan.SelectMany(row => Enumerable.Range(5, 6)
                .Select(m => new ResearchExecutionManifest.Evidence(
                    row, new DateOnly(2026, m, 1), new string('A', 64)))).ToArray();
            var manifest = ResearchExecutionManifest.Create(symbols, engine, historical);
            var executions = new ResearchQuantitativeExecutionStore(factory);
            foreach (var entry in historical)
                await executions.SaveAsync(entry.Row, entry.SourceSha256, entry.Month, engine,
                    new ResearchExperimentReplay.Result(0, 0, 0, 0, null, 0, false), initial, default);
            await new ResearchExecutionManifestStore(factory)
                .SaveAsync(symbols, engine, historical, initial, default);
            var stress = plan.First(x => x.Parameters.SlippagePctPerSide == .20m);
            var freezes = new IndependentResearchFreezeStore(factory, clock);
            await freezes.SavePairAsync(stress, manifest.Id, default);
            var bridge = new RafaelAuditedResearchAllocation(factory, freezes, clock);
            var snapshot = new RafaelCapitalSnapshot(80m, 20m, 100m, false);
            var limits = new RafaelAllocationLimits(30m, 40m, 15m);
            RafaelAgentEvidence[] agents =
            [
                new("market-btc", 10m, 1m, true),
                new("market-eth", 0m, .8m, true),
                new("market-sol", 0m, 1m, false)
            ];

            // Without complete evidence, the six-month validation gate remains closed.
            var pending = await bridge.EvaluateAsync(stress, manifest.Id, snapshot, limits, agents);
            Assert.Equal("VALIDATION_PENDING", pending.ResearchStatus);
            Assert.All(pending.Allocations, a => Assert.Equal(0m, a.ResearchAmount));
            Assert.False(pending.TradingAuthorized);

            clock.Now = new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero);
            foreach (var frozen in await db.IndependentResearchFreezes.ToListAsync())
            {
                var parameters = System.Text.Json.JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(frozen.ParametersJson)!;
                var row = new ResearchExperimentPlan.Row(frozen.Symbol, parameters);
                foreach (var month in Enumerable.Range(0, 6)
                    .Select(i => new DateOnly(2026, 12, 1).AddMonths(i)))
                {
                    var evidence = new IndependentResearchGate.Evidence(
                        month, (parameters.FeePctPerSide + parameters.SlippagePctPerSide) / 100,
                        6, 30, 10, 1, false);
                    var hash = new string('B', 64);
                    var id = ResearchExperimentExecutionIdentity.Create(
                        row, hash, month, ResearchExperimentReplay.HistoricalEngineVersion);
                    db.IndependentResearchEvidence.Add(new RAC.Domain.IndependentResearchEvidenceRecord
                    {
                        ExecutionId = id,
                        FreezeId = frozen.FreezeId,
                        SourceSha256 = hash,
                        Month = month,
                        EvidenceJson = System.Text.Json.JsonSerializer.Serialize(evidence),
                        Digest = IndependentResearchArchiveEvidence.Digest(id, frozen.FreezeId, evidence),
                        RecordedUtc = clock.Now
                    });
                }
            }
            await db.SaveChangesAsync();

            var reviewed = await bridge.EvaluateAsync(stress, manifest.Id, snapshot, limits, agents);
            Assert.Equal("HUMAN_REVIEW_REQUIRED", reviewed.ResearchStatus);
            Assert.Equal("NO_ALERT", reviewed.DeteriorationStatus);
            Assert.Equal(64, reviewed.ApprovalDigest.Length);
            Assert.False(reviewed.TradingAuthorized);
            Assert.Equal(5m, reviewed.Allocations.Sum(x => x.ResearchAmount));
            Assert.Equal(5m, reviewed.Allocations.Single(x => x.AgentId == "market-btc").ResearchAmount);
            Assert.Equal(0m, reviewed.Allocations.Single(x => x.AgentId == "market-eth").ResearchAmount);
            Assert.Equal(0m, reviewed.Allocations.Single(x => x.AgentId == "market-sol").ResearchAmount);
            Assert.All(reviewed.Allocations, a => Assert.False(a.TradingAuthorized));

            var locked = await bridge.EvaluateAsync(stress, manifest.Id,
                snapshot with { RiskLocked = true }, limits, agents);
            Assert.All(locked.Allocations, a => Assert.Equal(0m, a.ResearchAmount));

            var unvalidated = await bridge.EvaluateAsync(stress, manifest.Id,
                snapshot, limits, agents.Select(x => x with { IndependentValidation = false }).ToArray());
            Assert.All(unvalidated.Allocations, a => Assert.Equal(0m, a.ResearchAmount));

            var deteriorated = await db.IndependentResearchEvidence.FirstAsync();
            var metrics = System.Text.Json.JsonSerializer.Deserialize<IndependentResearchGate.Evidence>(
                deteriorated.EvidenceJson)!;
            deteriorated.EvidenceJson = System.Text.Json.JsonSerializer.Serialize(metrics with { Unresolved = true });
            // Append-only SQL trigger must reject tampering with persisted evidence.
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
