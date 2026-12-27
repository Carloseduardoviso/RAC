using System.Text.Json;
using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacSyntheticPaperAttributionTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddDays(30);
    private static readonly DateTimeOffset At = End.AddHours(1);
    private static readonly Guid PortfolioA = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid PortfolioB = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private static readonly string Ledger = new('A', 64);
    private static readonly string OtherLedger = new('B', 64);

    private static PaperFill Fill(long id, string symbol, string side, decimal price, decimal fee,
        decimal? pnl = null) => new()
    {
        Id = id, Symbol = symbol, Side = side, Reason = "fixture", Quantity = 1m,
        PriceBrl = price, FeeBrl = fee, RealizedPnlBrl = pnl,
        ExecutedUtc = Start.AddMinutes(id), SignalClosedUtc = Start.AddMinutes(id - 1)
    };

    private static PaperFill[] Fills() =>
    [
        Fill(1, "BTCUSDT", "BUY", 10m, .10m), Fill(2, "BTCUSDT", "SELL", 12m, .12m, 1.78m),
        Fill(3, "ETHUSDT", "BUY", 20m, .20m), Fill(4, "ETHUSDT", "SELL", 19m, .19m, -1.39m)
    ];

    private static Type Contract()
    {
        var type = typeof(PaperLedgerAssessment).Assembly.GetType("RAC.Application.RacSyntheticPaperAttribution");
        Assert.True(type is not null, "Missing isolated synthetic paper attribution contract");
        return type!;
    }

    private static object Scope(string mode = "SYNTHETIC_PAPER", string? ledger = null,
        DateTimeOffset? start = null, DateTimeOffset? end = null, DateTimeOffset? evaluated = null) =>
        Activator.CreateInstance(Contract().GetNestedType("Scope")!, mode, ledger ?? Ledger,
            start ?? Start, end ?? End, evaluated ?? At)!;

    private static object Tag(PaperFill fill, Guid? portfolio = null, string? strategy = null,
        string? factor = null, DateTimeOffset? available = null, PaperStrategyLineage.Reference? reference = null) =>
        Activator.CreateInstance(Contract().GetNestedType("Tag")!, portfolio ?? (fill.Symbol == "ETHUSDT" ? PortfolioB : PortfolioA),
            strategy ?? (fill.Symbol == "ETHUSDT" ? "fixture-v2" : "fixture-v1"),
            factor ?? "declared-factor", available ?? fill.ExecutedUtc,
            reference ?? PaperStrategyLineage.Bind(Ledger, fill))!;

    private static object[] Tags(PaperFill[] fills) => fills.Select(x => Tag(x)).ToArray();

    private static dynamic Build(PaperFill[] fills, object[] tags, PaperPosition[]? positions = null, object? scope = null)
    {
        var array = Array.CreateInstance(Contract().GetNestedType("Tag")!, tags.Length);
        for (var i = 0; i < tags.Length; i++) array.SetValue(tags[i], i);
        return Contract().GetMethod("Evaluate")!.Invoke(null, [scope ?? Scope(), fills, positions ?? [], array])!;
    }

    private static void NoAuthority(dynamic result)
    {
        Assert.False((bool)result.HistoricalCustodyVerified);
        Assert.False((bool)result.CausalityVerified);
        Assert.False((bool)result.RiskChangeAuthorized);
        Assert.False((bool)result.PromotionAuthorized);
        Assert.False((bool)result.TradingAuthorized);
    }

    private static void Blocked(dynamic result, string status)
    {
        Assert.Equal(status, (string)result.Status);
        Assert.False((bool)result.DeclaredReconciled);
        Assert.Empty((System.Collections.IEnumerable)result.Rows);
        Assert.Null((decimal?)result.GrossPnlBrl);
        Assert.Null((decimal?)result.ClosedFeesBrl);
        Assert.Null((decimal?)result.RealizedNetPnlBrl);
        Assert.Null((decimal?)result.ClosedCostBasisBrl);
        Assert.Null((string?)result.EvidenceSha256);
        NoAuthority(result);
    }

    private static dynamic Row(dynamic result, Guid portfolio, string symbol, string strategy, string factor)
    {
        foreach (dynamic row in result.Rows)
            if ((Guid)row.PortfolioId == portfolio && (string)row.Symbol == symbol &&
                (string)row.StrategyVersion == strategy && (string)row.FactorLabel == factor)
                return row;
        throw new InvalidOperationException("Expected synthetic attribution row missing");
    }

    [Fact]
    public void ClosedPairsConserveWholeLedgerAcrossPortfolioAssetStrategyAndFactorDeclarations()
    {
        var fills = Fills();
        dynamic result = Build(fills, Tags(fills));
        Assert.True((bool)result.DeclaredReconciled);
        Assert.Equal(2, (int)result.Rows.Count);
        Assert.Equal(2, (int)result.ClosedTrades);
        Assert.Equal(1m, (decimal?)result.GrossPnlBrl);
        Assert.Equal(.61m, (decimal?)result.ClosedFeesBrl);
        Assert.Equal(.39m, (decimal?)result.RealizedNetPnlBrl);
        Assert.Equal(30.3m, (decimal?)result.ClosedCostBasisBrl);
        dynamic btc = Row(result, PortfolioA, "BTCUSDT", "fixture-v1", "declared-factor");
        Assert.Equal(1.78m, (decimal)btc.RealizedNetPnlBrl);
        Assert.Equal(.22m, (decimal)btc.ClosedFeesBrl);
        dynamic eth = Row(result, PortfolioB, "ETHUSDT", "fixture-v2", "declared-factor");
        Assert.Equal(-1.39m, (decimal)eth.RealizedNetPnlBrl);
        Assert.Equal(.39m, (decimal)btc.ClosedFeesBrl + (decimal)eth.ClosedFeesBrl - .22m);
        Assert.Matches("^[A-F0-9]{64}$", (string)result.EvidenceSha256);
        NoAuthority(result);
    }

    [Fact]
    public void OpenPositionsNeverEnterRealizedTotalsOrFactorAttribution()
    {
        var fills = Fills().Append(Fill(5, "SOLUSDT", "BUY", 100m, 1m)).ToArray();
        var p = new PaperPosition { Id = 9, Symbol = "SOLUSDT", Quantity = 1m,
            EntryPriceBrl = 100m, EntryFeeBrl = 1m, LastPriceBrl = 200m,
            OpenedUtc = fills[^1].ExecutedUtc, SignalClosedUtc = fills[^1].SignalClosedUtc };
        dynamic result = Build(fills, Tags(fills), [p]);
        Assert.True((bool)result.DeclaredReconciled);
        Assert.Equal(1, (int)result.OpenPositions);
        Assert.Equal(2, (int)result.Rows.Count);
        Assert.Equal(.39m, (decimal?)result.RealizedNetPnlBrl);
        Assert.Equal(30.3m, (decimal?)result.ClosedCostBasisBrl);
        NoAuthority(result);
    }

    [Fact]
    public void ExactLabelsAndDigestAreOrderIndependent()
    {
        var fills = Fills();
        var tags = Tags(fills);
        dynamic original = Build(fills, tags);
        dynamic shuffled = Build(fills.Reverse().ToArray(), tags.Reverse().ToArray());
        Assert.Equal(JsonSerializer.Serialize((object)original), JsonSerializer.Serialize((object)shuffled));
        tags[0] = Tag(fills[0], factor: "another-declared-factor");
        tags[1] = Tag(fills[1], factor: "another-declared-factor");
        dynamic relabeled = Build(fills, tags);
        Assert.NotEqual((string)original.EvidenceSha256, (string)relabeled.EvidenceSha256);
        Assert.False((bool)relabeled.CausalityVerified);
    }

    [Fact]
    public void MissingDuplicateOrExtraTagsSuppressAllAttribution()
    {
        var fills = Fills();
        var tags = Tags(fills);
        Blocked(Build(fills, tags[..3]), "LABELS_INCOMPLETE_OR_CONFLICTING");
        Blocked(Build(fills, [tags[0], tags[0], tags[2], tags[3]]), "LABELS_INCOMPLETE_OR_CONFLICTING");
        Blocked(Build(fills, [..tags, Tag(Fill(8, "SOLUSDT", "BUY", 3m, .1m))]),
            "LABELS_INCOMPLETE_OR_CONFLICTING");
    }

    [Fact]
    public void ExactFillDigestAndLedgerReferenceCannotBeSubstituted()
    {
        var fills = Fills();
        var tags = Tags(fills);
        fills[0].Reason = "changed-after-tag";
        Blocked(Build(fills, tags), "FILL_REFERENCE_MISMATCH");
        fills = Fills();
        tags = Tags(fills);
        tags[0] = Tag(fills[0], reference: PaperStrategyLineage.Bind(OtherLedger, fills[0]));
        Blocked(Build(fills, tags), "FILL_REFERENCE_MISMATCH");
    }

    [Fact]
    public void EntryAndExitMustSharePortfolioStrategyAndFactorLabels()
    {
        var fills = Fills();
        foreach (var changed in new[] { Tag(fills[1], portfolio: PortfolioB), Tag(fills[1], strategy: "other-version"),
            Tag(fills[1], factor: "other-factor") })
        {
            var tags = Tags(fills);
            tags[1] = changed;
            Blocked(Build(fills, tags), "PAIR_LABEL_MISMATCH");
        }
    }

    [Fact]
    public void UnavailableOrPrematureLabelNeverProducesPartialAttribution()
    {
        var fills = Fills();
        foreach (var available in new[] { At.AddSeconds(1), fills[3].ExecutedUtc.AddTicks(-1) })
        {
            var tags = Tags(fills);
            tags[3] = Tag(fills[3], available: available);
            Blocked(Build(fills, tags), "LABEL_OUTSIDE_EVIDENCE_WINDOW");
        }
    }

    [Fact]
    public void InvalidLedgerNeverPublishesGroupTotalsEvenWithMatchingDeclaredTags()
    {
        var fills = Fills();
        fills[3].RealizedPnlBrl = 100m;
        Blocked(Build(fills, Tags(fills)), "LEDGER_NOT_RECONCILED");
        var single = new[] { Fill(1, "BTCUSDT", "BUY", 10m, .1m) };
        Blocked(Build(single, Tags(single)), "LEDGER_NOT_RECONCILED");
    }

    [Fact]
    public void OutsideWindowAndRealModeRejectedWithoutHistoricalInference()
    {
        var fills = Fills();
        Blocked(Build(fills, Tags(fills), scope: Scope(mode: "REAL")), "INVALID_SCOPE");
        Blocked(Build(fills, Tags(fills), scope: Scope(evaluated: End.AddTicks(-1))), "INVALID_SCOPE");
        fills[3].ExecutedUtc = End;
        Blocked(Build(fills, Tags(fills)), "FILL_OUTSIDE_EVIDENCE_WINDOW");
        fills = Fills();
        fills[0].SignalClosedUtc = fills[0].ExecutedUtc.AddSeconds(1);
        Blocked(Build(fills, Tags(fills)), "FILL_OUTSIDE_EVIDENCE_WINDOW");
    }

    [Fact]
    public void SequentialPairsForSameSymbolMayHaveDifferentCompleteLabelsButNeverMergeGroups()
    {
        PaperFill[] fills = [Fill(1, "BTCUSDT", "BUY", 10m, .10m), Fill(2, "BTCUSDT", "SELL", 12m, .12m, 1.78m),
            Fill(3, "BTCUSDT", "BUY", 20m, .20m), Fill(4, "BTCUSDT", "SELL", 19m, .19m, -1.39m)];
        var tags = Tags(fills);
        tags[2] = Tag(fills[2], portfolio: PortfolioB, strategy: "fixture-v2");
        tags[3] = Tag(fills[3], portfolio: PortfolioB, strategy: "fixture-v2");
        dynamic result = Build(fills, tags);
        Assert.True((bool)result.DeclaredReconciled);
        Assert.Equal(2, (int)result.Rows.Count);
        Assert.Equal(.39m, (decimal?)result.RealizedNetPnlBrl);
    }
}
