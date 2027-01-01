using RAC.Application;
using Account = RAC.Application.RacSyntheticPortfolioCashReview.ExpectedAccount;
using Positions = RAC.Application.RacSyntheticPortfolioPositionReview;
using Snapshot = RAC.Application.RacSyntheticPortfolioCombinedSnapshot;
using Review = RAC.Application.RacSyntheticPortfolioBalanceReconciliation;
using Router = RAC.Application.RacPaperRoutingSimulation;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioBalanceReconciliationTests
{
    private static readonly DateOnly Start = new(2026, 1, 1), End = new(2026, 2, 1);
    private static readonly DateTimeOffset At = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Account A = new("SYNTH_A", "SYNTH_INST", "SYNTH_ACCOUNT", "BRL");
    private static readonly Review.Mapping Mapping = new("EXEMPLO_A", A, "SYNTH_ASSET");
    private static readonly Positions.Position Asset = new("SYNTH_ASSET", "EQUITY", 2, 100, 120);

    private static string Statement(Account a, int cash) =>
        $"source,account,currency,start,end,opening,closing,count\n{a.InstitutionId},{a.AccountId},{a.Currency},2026-01-01,2026-02-01,{cash},{cash},0\nline,booked,kind,amount";

    private static Snapshot Fixture(int? cash, bool positionStatement = true, bool emptyPositions = false,
        bool extraAccount = false, bool otherAsset = false)
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A", "Fictional portfolio", At);
        var accounts = extraAccount ? new[] { A, A with { AccountId = "SYNTH_OTHER" } } : new[] { A };
        var cashSnapshot = RacSyntheticPortfolioCashSnapshot.Create(registry, Start, End, accounts,
            cash.HasValue ? accounts.Select(a => Statement(a, cash.Value)).ToArray() : []);
        var declarations = accounts.Select(a => new Positions.Declaration(a,
            emptyPositions ? [] : otherAsset ? [Asset with { AssetId = "SYNTH_OTHER" }] : [Asset])).ToArray();
        return Snapshot.Create(cashSnapshot, declarations,
            positionStatement ? declarations.Select(d => new Positions.Statement(d.Scope, End, d.Positions)).ToArray() : []);
    }

    private static Review.Observation Initial(int cash, int quantity, string source = "EXEMPLO_A")
    {
        // Only construct a read-only initial virtual fixture. No reservation, execution,
        // settlement or financial action occurs in this test.
        var router = new Router([new(source, "BRL", 100, 100, 0, 0, 10, cash, quantity, At)]);
        return new(source, End, "BRL", "SYNTH_ASSET", router.ReadBalance(source));
    }

    private static Snapshot Restore(Snapshot snapshot)
    {
        using var bytes = new MemoryStream();
        snapshot.Save(bytes);
        bytes.Position = 0;
        return Snapshot.Load(bytes);
    }

    [Fact]
    public void Exact_declared_cash_and_quantity_match_after_snapshot_restore_without_authorizing_anything()
    {
        var snapshot = Fixture(1300);
        var restored = Restore(snapshot);
        var observation = Initial(1300, 2);
        var report = Review.Compare(restored, [Mapping], [observation]);
        var row = Assert.Single(report.Rows);
        Assert.Equal("MATCH", row.CashStatus);
        Assert.Equal("MATCH", row.QuantityStatus);
        Assert.Equal(1300L, row.DeclaredCashMinorUnits);
        Assert.Equal(2m, row.DeclaredQuantity);
        Assert.Equal(restored.SnapshotSha256, report.SnapshotSha256);
        Assert.Equal(restored.Report.AsOf, report.DeclaredAsOf);
        Assert.True(report.DeclaredMatchComplete);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.CustodyVerified);
        Assert.False(report.SettlementVerified);
        Assert.False(report.ObservationTimeVerified);
        Assert.False(report.ObservationCurrencyVerified);
        Assert.False(report.ObservationAssetVerified);
        Assert.Equal("DECLARED_BALANCE_COMPARISON_ONLY", report.Scope);
        var repeated = Review.Compare(snapshot, [Mapping], [observation]);
        Assert.Equal(report.EvidenceSha256, repeated.EvidenceSha256);
        Assert.Equal(report.Rows, repeated.Rows);
    }

    [Fact]
    public void Compare_cash_and_quantity_independently_without_inventing_missing_values()
    {
        var cashMissing = Assert.Single(Review.Compare(Fixture(null), [Mapping], [Initial(0, 2)]).Rows);
        Assert.Equal("NOT_OBSERVED", cashMissing.CashStatus);
        Assert.Null(cashMissing.DeclaredCashMinorUnits);
        Assert.Equal("MATCH", cashMissing.QuantityStatus);
        Assert.Equal(2m, cashMissing.DeclaredQuantity);

        var positionMissing = Review.Compare(Fixture(0, positionStatement: false), [Mapping], [Initial(0, 0)]);
        var row = Assert.Single(positionMissing.Rows);
        Assert.False(positionMissing.DeclaredMatchComplete);
        Assert.Equal("MATCH", row.CashStatus);
        Assert.Equal(0L, row.DeclaredCashMinorUnits);
        Assert.Equal("NOT_OBSERVED", row.QuantityStatus);
        Assert.Null(row.DeclaredQuantity);

        var empty = Review.Compare(Fixture(0, emptyPositions: true), [Mapping], [Initial(0, 0)]);
        Assert.True(empty.DeclaredMatchComplete);
        Assert.Equal(0m, Assert.Single(empty.Rows).DeclaredQuantity);
    }

    [Fact]
    public void A_reconciled_nonempty_statement_for_another_asset_does_not_establish_zero_for_the_mapped_asset()
    {
        var report = Review.Compare(Fixture(0, otherAsset: true), [Mapping], [Initial(0, 0)]);
        var row = Assert.Single(report.Rows);
        Assert.Equal("MATCH", row.CashStatus);
        Assert.Equal("NOT_OBSERVED", row.QuantityStatus);
        Assert.Null(row.DeclaredQuantity);
        Assert.False(report.DeclaredMatchComplete);
        Assert.False(report.ObservationAssetVerified);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void A_mismatch_in_one_dimension_does_not_turn_the_other_into_a_match_or_unknown()
    {
        var cash = Review.Compare(Fixture(1300), [Mapping], [Initial(1299, 2)]);
        Assert.False(cash.DeclaredMatchComplete);
        Assert.Equal("MISMATCH", Assert.Single(cash.Rows).CashStatus);
        Assert.Equal("MATCH", Assert.Single(cash.Rows).QuantityStatus);
        var quantity = Review.Compare(Fixture(1300), [Mapping], [Initial(1300, 1)]);
        Assert.False(quantity.DeclaredMatchComplete);
        Assert.Equal("MATCH", Assert.Single(quantity.Rows).CashStatus);
        Assert.Equal("MISMATCH", Assert.Single(quantity.Rows).QuantityStatus);
    }

    [Fact]
    public void Missing_observation_remains_incomplete_even_for_known_zero_snapshot()
    {
        var report = Review.Compare(Fixture(0, emptyPositions: true), [Mapping], []);
        var row = Assert.Single(report.Rows);
        Assert.False(report.DeclaredMatchComplete);
        Assert.Equal("NOT_OBSERVED", row.CashStatus);
        Assert.Equal("NOT_OBSERVED", row.QuantityStatus);
        Assert.Equal(0L, row.DeclaredCashMinorUnits);
        Assert.Equal(0m, row.DeclaredQuantity);
        Assert.Null(row.FixtureCashMinorUnits);
        Assert.Null(row.FixtureQuantity);
    }

    [Fact]
    public void Rejects_ambiguous_mapping_unexpected_source_wrong_cutoff_and_aggregate_cash_disaggregation()
    {
        var fixture = Fixture(1300);
        var observation = Initial(1300, 2);
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture, [Mapping, Mapping], [observation]));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture,
            [Mapping, Mapping with { Source = "EXEMPLO_B" }], [observation]));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture, [Mapping], [observation, observation]));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture, [Mapping], [Initial(1300, 2, "EXEMPLO_B")]));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture, [Mapping], [observation with { DeclaredAsOf = Start }]));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture, [Mapping], [observation with { DeclaredCurrency = "USD" }]));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture, [Mapping], [observation with { DeclaredAssetId = "SYNTH_OTHER" }]));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture,
            [Mapping with { Scope = A with { Currency = "USD" } }], []));
        Assert.Throws<ArgumentException>(() => Review.Compare(fixture,
            [Mapping with { AssetId = "SYNTH_" }], []));
        Assert.Throws<ArgumentException>(() => Review.Compare(Fixture(1300, extraAccount: true), [Mapping], [observation]));
    }
}
