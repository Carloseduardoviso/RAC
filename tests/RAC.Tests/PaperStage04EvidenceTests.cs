using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Services;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class PaperStage04EvidenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static PaperFill Fill(long id, string symbol, string side, decimal price, decimal fee,
        decimal? pnl = null) => new()
    {
        Id = id, Symbol = symbol, Side = side, Reason = "synthetic", Quantity = 1m,
        PriceBrl = price, FeeBrl = fee, RealizedPnlBrl = pnl,
        ExecutedUtc = Now.AddMinutes(-60 + id), SignalClosedUtc = Now.AddMinutes(-61 + id)
    };

    private static PaperFill[] ProfitablePair() =>
        [Fill(1, "BTCUSDT", "BUY", 10m, .10m), Fill(2, "BTCUSDT", "SELL", 12m, .12m, 1.78m)];

    [Fact]
    public void Reconciles_net_once_and_separates_unrealized_positions()
    {
        var fills = ProfitablePair().Append(Fill(3, "ETHUSDT", "BUY", 5m, .05m)).ToArray();
        var open = new PaperPosition
        { Symbol = "ETHUSDT", Quantity = 1, EntryPriceBrl = 5m, EntryFeeBrl = .05m, LastPriceBrl = 6m };
        var result = PaperLedgerAssessment.Evaluate(fills, [open]);
        Assert.Equal("RECONCILED_CLOSED_TRADES", result.Status);
        Assert.Equal(1, result.ClosedTrades);
        Assert.Equal(1, result.OpenPositions);
        Assert.Equal(2m, result.GrossPnlBrl);
        Assert.Equal(.22m, result.ClosedFeesBrl);
        Assert.Equal(1.78m, result.RealizedNetPnlBrl);
        Assert.Equal(10.10m, result.ClosedCostBasisBrl);
        Assert.Equal(1, result.WinningTrades);
    }

    [Fact]
    public void Missing_or_inconsistent_records_never_report_profit()
    {
        var noTrades = PaperLedgerAssessment.Evaluate([], []);
        Assert.Equal("NO_CLOSED_TRADES", noTrades.Status);
        Assert.Null(noTrades.RealizedNetPnlBrl);

        var pair = ProfitablePair();
        pair[1].RealizedPnlBrl = 5m;
        var result = PaperLedgerAssessment.Evaluate(pair, []);
        Assert.Equal("INCONSISTENT_LEDGER", result.Status);
        Assert.Null(result.RealizedNetPnlBrl);

        Assert.Equal("INCONSISTENT_LEDGER",
            PaperLedgerAssessment.Evaluate([Fill(1, "BTCUSDT", "SELL", 12m, .12m, 1.78m)], []).Status);
        pair = ProfitablePair();
        pair[1].RealizedPnlBrl = null;
        Assert.Equal("INCONSISTENT_LEDGER", PaperLedgerAssessment.Evaluate(pair, []).Status);
    }

    private static PaperMonitorSample[] SteadySamples() => Enumerable.Range(0, 31).Select(i =>
    {
        var timestamp = Now.AddMinutes(i - 30);
        return new PaperMonitorSample
        {
            Id = i + 1, RecordedUtc = timestamp, LastPaperCycleUtc = timestamp.AddSeconds(-20),
            Running = true, EquityBrl = 100m, CashBrl = 100m, ReadyAgents = RacMarketSymbols.Supported.Length
        };
    }).ToArray();

    [Fact]
    public void Observed_continuity_and_profit_do_not_grant_homologation()
    {
        var ledger = PaperLedgerAssessment.Evaluate(ProfitablePair(), []);
        var result = PaperStage04Readiness.Evaluate(ledger, SteadySamples(), Now);
        Assert.Equal("BLOCKED_NO_QUALIFIED_EVIDENCE", result.StrategyStatus);
        Assert.Equal("OBSERVED_LOCAL_CONTINUITY", result.ObservationStatus);
        Assert.Equal("BLOCKED_NO_QUALIFIED_STRATEGY", result.SustainedHomologationStatus);
        Assert.False(result.Homologated);
        Assert.False(result.OrderPlacementEnabled);

        var review = new RacResearchPromotionGate.Decision("RESEARCH_REVIEW_ONLY", [], true, false);
        result = PaperStage04Readiness.Evaluate(ledger, SteadySamples(), Now, review);
        Assert.Equal("INDEPENDENT_HOMOLOGATION_PENDING", result.StrategyStatus);
        Assert.Equal("INDEPENDENT_SUSTAINED_REVIEW_PENDING", result.SustainedHomologationStatus);
        Assert.False(result.Homologated);
    }

    [Fact]
    public void Inactive_locked_stale_or_discontinuous_paper_is_not_a_sustained_run()
    {
        var ledger = PaperLedgerAssessment.Evaluate([], []);
        var samples = SteadySamples();
        samples[15].RiskLocked = true;
        Assert.Equal("INSUFFICIENT_OBSERVATION",
            PaperStage04Readiness.Evaluate(ledger, samples, Now).ObservationStatus);
        samples = SteadySamples();
        samples[15].Running = false;
        Assert.Equal("INSUFFICIENT_OBSERVATION",
            PaperStage04Readiness.Evaluate(ledger, samples, Now).ObservationStatus);
        samples = SteadySamples();
        samples[15].LastPaperCycleUtc = samples[15].RecordedUtc.AddMinutes(-5);
        Assert.Equal("INSUFFICIENT_OBSERVATION",
            PaperStage04Readiness.Evaluate(ledger, samples, Now).ObservationStatus);
        Assert.Equal("INSUFFICIENT_OBSERVATION",
            PaperStage04Readiness.Evaluate(ledger, SteadySamples().Where((_,i) => i is < 13 or > 16).ToArray(), Now).ObservationStatus);
    }

    [Fact]
    public async Task Validation_api_reports_reconciled_ledger_without_mutation()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_STAGE04_EVIDENCE_" +
                Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True")
            .Options;
        try
        {
            await using (var seed = new RacDbContext(options))
            {
                await seed.Database.EnsureCreatedAsync();
                var pair = ProfitablePair();
                foreach (var fill in pair) fill.Id = 0;
                seed.PaperFills.AddRange(pair);
                seed.PaperAccounts.Add(new PaperAccount { Id = 1, Running = false });
                await seed.SaveChangesAsync();
            }
            var service = new RacStrategyService(new Factory(options));
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(await service.ValidationAsync(default)));
            var root = json.RootElement;
            Assert.Equal(1.78m, root.GetProperty("paperNetProfitability").GetProperty("RealizedNetPnlBrl").GetDecimal());
            Assert.Equal("BLOCKED_NO_QUALIFIED_EVIDENCE", root.GetProperty("stage04Readiness").GetProperty("StrategyStatus").GetString());
            Assert.False(root.GetProperty("stage04Readiness").GetProperty("OrderPlacementEnabled").GetBoolean());
            await using var read = new RacDbContext(options);
            Assert.Equal(2, await read.PaperFills.CountAsync());
            Assert.False((await read.PaperAccounts.SingleAsync()).Running);
            Assert.Empty(await read.TestnetOrders.ToListAsync());
            Assert.Empty(await read.Orders.ToListAsync());
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
}