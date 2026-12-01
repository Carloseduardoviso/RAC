using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RafaelCarlosAnaResearchReviewTests
{
    private sealed class UnusedFactory : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => throw new InvalidOperationException("Audited SQL missing.");
    }

    private static RafaelCarlosAnaResearchReview Create()
    {
        var factory = new UnusedFactory();
        var clock = TimeProvider.System;
        return new(new RafaelAuditedResearchAllocation(
            factory, new IndependentResearchFreezeStore(factory, clock), clock));
    }

    private static ResearchExperimentPlan.Row Stress() =>
        ResearchExperimentPlan.Build(["BTCUSDT"])
            .First(x => x.Parameters.SlippagePctPerSide == .20m);

    private static readonly Guid EvidenceId = Guid.Parse("03ae7c24-4650-467b-8249-2a4bd0809431");

    private static RafaelStoredCapital Capital(bool locked = false) =>
        new(new RafaelCapitalSnapshot(80m, 20m, 100m, locked),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, 1, 1, 0m, 100m);

    private static CarlosFinancialEvidenceResult Carlos(string status = "HUMAN_REVIEW_REQUIRED") =>
        new(status, [EvidenceId], ["HUMAN_REVIEW_REQUIRED"]);

    private static RacAnaAdvisoryResult Ana(string status = "HUMAN_REVIEW_REQUIRED", bool linked = true) =>
        new(status, ["HUMAN_REVIEW_REQUIRED"], linked ? [EvidenceId] : []);

    private static RafaelAgentEvidence[] Agents() =>
        [new("market-btc", 0m, 1m, true)];

    private static Task<RafaelCarlosAnaResearchResult> Review(
        RafaelStoredCapital? capital, CarlosFinancialEvidenceResult carlos,
        RacAnaAdvisoryResult ana, RafaelAgentEvidence[]? agents = null)
    {
        return Create().EvaluateAsync(
            Stress(), new string('A', 64), capital,
            new RafaelAllocationLimits(30m, 40m, 15m), agents ?? Agents(),
            carlos, ana, DateTimeOffset.UtcNow, TimeSpan.FromHours(1), .01m);
    }

    [Fact]
    public async Task LockedCapitalStopsBeforeAuditedResearchAndPreservesZeroAllocations()
    {
        var result = await Review(Capital(locked: true), Carlos(), Ana());
        Assert.Equal("RISK_LOCKED", result.Status);
        Assert.Equal("NOT_EVALUATED", result.ResearchStatus);
        Assert.All(result.Allocations, x => Assert.Equal(0m, x.ResearchAmount));
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public async Task CarlosRiskLockOrAnaRiskReviewFailsClosed()
    {
        var carlosLocked = await Review(Capital(), Carlos("RISK_LOCKED"), Ana());
        Assert.Equal("RISK_LOCKED", carlosLocked.Status);
        var anaRisk = await Review(Capital(), Carlos(), Ana("RISK_REVIEW_REQUIRED"));
        Assert.Equal("REVIEW_REQUIRED", anaRisk.Status);
        Assert.All(anaRisk.Allocations, x => Assert.Equal(0m, x.ResearchAmount));
    }

    [Fact]
    public async Task UnverifiedEvidenceAndMissingCapitalCannotAdvanceReview()
    {
        var unlinked = await Review(Capital(), Carlos(), Ana(linked: false));
        Assert.Contains("CARLOS_EVIDENCE_NOT_CONFIRMED_BY_ANA", unlinked.Reasons);
        Assert.Equal("NOT_EVALUATED", unlinked.ResearchStatus);
        var missing = await Review(null, Carlos(), Ana());
        Assert.Equal("REVIEW_REQUIRED", missing.Status);
        Assert.All(missing.Allocations, x => Assert.Equal(0m, x.ResearchAmount));
    }

    [Fact]
    public async Task MissingIndependentAgentValidationFailsClosed()
    {
        var result = await Review(Capital(), Carlos(), Ana(),
            [new RafaelAgentEvidence("market-btc", 0m, 1m, false)]);
        Assert.Contains("INDEPENDENT_AGENT_VALIDATION_REQUIRED", result.Reasons);
        Assert.Equal("NOT_EVALUATED", result.ResearchStatus);
    }

    [Fact]
    public async Task EvenCollectiveAgreementCannotBypassMissingSqlAudit()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Review(Capital(), Carlos(), Ana()));
    }
}
