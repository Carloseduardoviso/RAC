using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacStage12TemporalProvenanceTests
{
    private static readonly DateTimeOffset Now=new(2026,12,27,0,0,0,TimeSpan.Zero);
    private static readonly TimeSpan Fresh=TimeSpan.FromMinutes(5);

    private static PaperAccount Account(bool open=true)=>new()
    {
        Id=1,CashBrl=open?91.68m:101.78m,TotalContributionsBrl=100m,
        LastEquityBrl=open?121.68m:101.78m,PeakEquityBrl=open?121.68m:101.78m,
        DailyStartEquityBrl=100m,UpdatedUtc=Now
    };

    private static PaperFill[] Fills(bool open=true)
    {
        var closed=new PaperFill[]{
            new(){Id=1,Symbol="BTCUSDT",Side="BUY",Reason="synthetic",Quantity=1,PriceBrl=10,FeeBrl=.10m,
                ExecutedUtc=Now.AddMinutes(-10),SignalClosedUtc=Now.AddMinutes(-11)},
            new(){Id=2,Symbol="BTCUSDT",Side="SELL",Reason="synthetic",Quantity=1,PriceBrl=12,FeeBrl=.12m,
                RealizedPnlBrl=1.78m,ExecutedUtc=Now.AddMinutes(-5),SignalClosedUtc=Now.AddMinutes(-6)}
        };
        if(!open)return closed;
        return [..closed,new PaperFill{Id=3,Symbol="ETHUSDT",Side="BUY",Reason="synthetic",Quantity=1,PriceBrl=10,FeeBrl=.10m,
            ExecutedUtc=Now.AddMinutes(-3),SignalClosedUtc=Now.AddMinutes(-4)}];
    }

    private static PaperPosition Position(PaperFill entry)=>new()
    {
        Id=1,Symbol=entry.Symbol,Quantity=entry.Quantity,EntryPriceBrl=entry.PriceBrl,
        EntryFeeBrl=entry.FeeBrl,LastPriceBrl=30m,OpenedUtc=entry.ExecutedUtc,SignalClosedUtc=entry.SignalClosedUtc
    };

    private static RacCapitalReinvestmentPlanning.Result Evaluate(PaperAccount account,PaperFill[] fills,PaperPosition[] positions,
        DateTimeOffset? cutoff=null)
    {
        var asOf=cutoff??Now;
        var treasury=new RacTreasuryAccount("paper","paper-account-1","BRL",account.CashBrl,account.CashBrl,asOf);
        return RacCapitalReinvestmentPlanning.Evaluate(account,fills,positions,treasury,[],
            new(true,100m,0m,true),asOf,Fresh);
    }

    [Theory]
    [InlineData("missing-buy-signal")]
    [InlineData("missing-sell-signal")]
    [InlineData("missing-fill-time")]
    [InlineData("missing-open-time")]
    [InlineData("missing-position-signal")]
    [InlineData("different-open-time")]
    [InlineData("different-position-signal")]
    public void InvalidOrMissingTemporalProvenanceNeverReconcilesVirtualCapital(string scenario)
    {
        var account=Account();var fills=Fills();var position=Position(fills[^1]);
        switch(scenario)
        {
            case "missing-buy-signal":fills[0].SignalClosedUtc=default;break;
            case "missing-sell-signal":fills[1].SignalClosedUtc=default;break;
            case "missing-fill-time":fills[0].ExecutedUtc=default;fills[0].SignalClosedUtc=default;break;
            case "missing-open-time":position.OpenedUtc=default;position.SignalClosedUtc=default;break;
            case "missing-position-signal":position.SignalClosedUtc=default;break;
            case "different-open-time":position.OpenedUtc=position.OpenedUtc.AddTicks(1);break;
            case "different-position-signal":position.SignalClosedUtc=position.SignalClosedUtc.AddTicks(1);break;
        }
        var result=Evaluate(account,fills,[position]);
        Assert.Equal("LEDGER_NOT_RECONCILED",result.Status);
        Assert.Null(result.RealizedNetProfitBrl);
        Assert.Null(result.UnrealizedProfitBrl);
        Assert.Null(result.TotalNetProfitBrl);
        Assert.Equal(0m,result.ResearchReinvestmentCeilingBrl);
        Assert.Null(result.HypotheticalProjection);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.TransferAuthorized);
        Assert.False(result.RiskIncreaseAuthorized);
        Assert.False(result.IndependentEvidenceAuthenticated);
    }

    [Fact]
    public void DefaultCutoffCannotTurnMissingTimestampIntoFreshEvidence()
    {
        var account=Account(false);account.UpdatedUtc=default;
        var fills=Fills(false);
        foreach(var fill in fills){fill.ExecutedUtc=default;fill.SignalClosedUtc=default;}
        Assert.Throws<ArgumentException>(()=>Evaluate(account,fills,[],default(DateTimeOffset)));
    }

    [Fact]
    public void CoherentPositionProvenanceSurvivesIdenticalInstantWithDifferentOffset()
    {
        var fills=Fills();var position=Position(fills[^1]);
        // Offset representation is not a new instant in datetimeoffset evidence.
        position.OpenedUtc=position.OpenedUtc.ToOffset(TimeSpan.FromHours(-4));
        position.SignalClosedUtc=position.SignalClosedUtc.ToOffset(TimeSpan.FromHours(-4));
        var result=Evaluate(Account(),fills,[position]);
        Assert.Equal("RESEARCH_PLANNING_ONLY",result.Status);
        Assert.NotNull(result.EvidenceSha256);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.TransferAuthorized);
        Assert.False(result.RiskIncreaseAuthorized);
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task ActualDisposableReaderDoesNotExposeLedgerWithMismatchedOpenPurchaseTime()
    {
        Assert.True(OperatingSystem.IsWindows());
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_STAGE12_TEMPORAL_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=factory.CreateDbContext())
            {
                await db.Database.MigrateAsync();
                var account=Account();
                var fills=Fills();
                var position=Position(fills[^1]);position.Id=0;
                position.OpenedUtc=position.OpenedUtc.AddSeconds(1);
                foreach(var fill in fills)fill.Id=0;
                db.PaperAccounts.Add(account);
                db.PaperFills.AddRange(fills);
                db.PaperPositions.Add(position);
                await db.SaveChangesAsync();
            }
            var reader=new RacPaperCapitalReinvestmentReader(factory);
            var malformed=await reader.ReadAsync(Now,Fresh,null,default);
            Assert.Equal("LEDGER_NOT_RECONCILED",malformed.Status);
            Assert.Null(malformed.CashBrl);
            Assert.Null(malformed.TotalContributionsBrl);
            Assert.Null(malformed.Ledger);
            Assert.Null(malformed.Planning);
            await using(var db=factory.CreateDbContext())
            {
                var position=await db.PaperPositions.SingleAsync();
                var entry=await db.PaperFills.SingleAsync(x=>x.Symbol=="ETHUSDT"&&x.Side=="BUY");
                position.OpenedUtc=entry.ExecutedUtc;
                position.SignalClosedUtc=entry.SignalClosedUtc;
                await db.SaveChangesAsync();
            }
            var control=await reader.ReadAsync(Now,Fresh,null,default);
            Assert.Equal("TREASURY_EVIDENCE_REQUIRED",control.Status);
            Assert.Equal("RECONCILED_CLOSED_TRADES",control.Ledger!.Status);
            Assert.Null(control.Planning);
            Assert.False(control.TradingAuthorized);
            Assert.False(control.TransferAuthorized);
            await using var check=factory.CreateDbContext();
            Assert.False(await check.Orders.AnyAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
