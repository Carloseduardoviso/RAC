using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacStage08LearningClosureFactAttribute : FactAttribute
{
    public RacStage08LearningClosureFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_STAGE08_LEARNING_CHECK")!="1")
            Skip="Explicit pre-window research-only audit required.";
    }
}

public sealed class RacStage08LearningClosureLiveTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [RacStage08LearningClosureFact]
    public async Task ActualFrozenPairReachesAnaButDoesNotHomologatePaperBeforeIndependentWindow()
    {
        Assert.True(OperatingSystem.IsWindows());
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct=deadline.Token;
        var clock=TimeProvider.System;
        var now=clock.GetUtcNow();
        var window=IndependentResearchWindow.V2;
        Assert.True(DateOnly.FromDateTime(now.UtcDateTime)<window.Start,
            "This audit is intentionally scoped to the real pre-window freeze.");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+RacStage07V2FreezeLiveTests.DatabaseName+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=factory.CreateDbContext();
        Assert.True(await db.Database.CanConnectAsync(ct));
        var pair=await db.IndependentResearchFreezes.AsNoTracking().Where(x=>x.WindowVersion=="V2").ToArrayAsync(ct);
        Assert.Equal(2,pair.Length);
        Assert.Empty(await db.IndependentResearchEvidence.AsNoTracking().ToListAsync(ct));
        Assert.Empty(await db.PaperAccounts.AsNoTracking().ToListAsync(ct));
        Assert.Empty(await db.TestnetOrders.AsNoTracking().ToListAsync(ct));
        var stress=Assert.Single(pair,x=>JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(x.ParametersJson)!.SlippagePctPerSide==.20m);
        var row=new ResearchExperimentPlan.Row(stress.Symbol,JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(stress.ParametersJson)!);
        var freezes=new IndependentResearchFreezeStore(factory,clock,window);
        var reader=new IndependentResearchReviewReader(factory,freezes,clock);
        var review=await reader.ReadAsync(row,stress.ManifestId,ct);
        Assert.Equal("VALIDATION_PENDING",review.Classification.Status);
        Assert.Contains("COLLECT_COMPLETE_INDEPENDENT_EVIDENCE",review.Recommendations.Actions);
        Assert.DoesNotContain("REQUEST_ANA_HUMAN_REVIEW",review.Recommendations.Actions);
        Assert.False(review.TradingAuthorized);
        var ana=await new RacAnaRecentReview(factory,freezes).ReviewAsync(now,TimeSpan.FromMinutes(30),ct);
        Assert.Contains("RESEARCH:VERIFIED_FREEZES:2:2",ana.Reasons);
        Assert.Contains("RESEARCH:CLASSIFICATION:VALIDATION_PENDING",ana.Reasons);
        Assert.Contains("RESEARCH:ACTION:COLLECT_COMPLETE_INDEPENDENT_EVIDENCE",ana.Reasons);
        Assert.DoesNotContain(ana.Reasons,x=>x.StartsWith("RESEARCH:APPROVAL_DIGEST:",StringComparison.Ordinal));
        Assert.False(ana.TradingAuthorized);
        var gate=RacResearchPromotionGate.Evaluate(null,window,now,false,false);
        Assert.False(gate.ResearchReviewEligible);
        Assert.False(gate.TradingAuthorized);
        Assert.Contains("PROSPECTIVE_WINDOW_INCOMPLETE",gate.Reasons);
        var ledger=PaperLedgerAssessment.Evaluate([],[]);
        var paper=PaperStage04Readiness.Evaluate(ledger,[],now,gate);
        Assert.Equal("NO_CLOSED_TRADES",ledger.Status);
        Assert.Equal("BLOCKED_NO_QUALIFIED_EVIDENCE",paper.StrategyStatus);
        Assert.Equal("BLOCKED_NO_QUALIFIED_STRATEGY",paper.SustainedHomologationStatus);
        Assert.False(paper.Homologated);
        Assert.False(paper.OrderPlacementEnabled);
        Assert.Equal(2,await db.IndependentResearchFreezes.CountAsync(ct));
        Assert.False(await db.IndependentResearchEvidence.AnyAsync(ct));
        Assert.False(await db.PaperAccounts.AnyAsync(ct));
        Assert.False(await db.TestnetOrders.AnyAsync(ct));
        Assert.False(await db.Orders.AnyAsync(ct));
        Assert.False(db.ChangeTracker.HasChanges());
        Console.WriteLine("STAGE08_LEARNING_READONLY_OK FREEZES=2 INDEPENDENT_EVIDENCE=0/12 ANA=VALIDATION_PENDING PAPER=BLOCKED HOMOLOGATED=false TRADING=false");
    }
}
