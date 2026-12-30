using RAC.Application;
using Account = RAC.Application.RacSyntheticPortfolioCashReview.ExpectedAccount;
using Review = RAC.Application.RacSyntheticPortfolioPositionReview;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioPositionReviewTests
{
    private static readonly DateOnly At = new(2026, 2, 1);
    private static readonly Account A = new("SYNTH_A", "SYNTH_BROKER1", "SYNTH_ACC1", "BRL");
    private static readonly Account B = new("SYNTH_A", "SYNTH_BROKER2", "SYNTH_ACC2", "BRL");
    private static readonly Account C = new("SYNTH_B", "SYNTH_BROKER1", "SYNTH_ACC3", "USD");
    private static readonly Review.Position Equity = new("SYNTH_EQUITY", "EQUITY", 2, 1000, 1200);
    private static readonly Review.Position Fii = new("SYNTH_FII", "FII", 3, 600, 500);
    private static readonly Review.Position Crypto = new("SYNTH_CRYPTO", "CRYPTO", 0.125m, 200, 250);
    private static RacSyntheticPortfolioRegistry Registry()
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A", "Carteira A", new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        registry.Create("SYNTH_B", "Carteira B", new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        return registry;
    }
    private static Review.Declaration[] Expected() => [
        new(A, [Equity, Fii]), new(B, [Equity with { Quantity = 1, CostBasisMinorUnits = 500, MarkedMinorUnits = 700 }]),
        new(C, [Crypto])];
    private static Review.Statement[] Observed() => Expected().Select(x => new Review.Statement(x.Scope, At, x.Positions)).ToArray();
    private static Review.Report Build(Review.Declaration[]? expected = null, Review.Statement[]? observed = null,
        RacSyntheticPortfolioRegistry? registry = null) =>
        Review.Build(registry ?? Registry(), At, expected ?? Expected(), observed ?? Observed());

    [Fact]
    public void Aggregates_same_asset_across_accounts_without_mixing_currencies_or_classes()
    {
        var report = Build();
        Assert.True(report.Complete);
        Assert.Equal("SYNTHETIC_ONLY", report.Scope);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.CustodyVerified);
        Assert.False(report.MarketPricesVerified);
        var brl = Assert.Single(report.Portfolios, p => p.Currency == "BRL");
        var usd = Assert.Single(report.Portfolios, p => p.Currency == "USD");
        Assert.Equal(2, brl.ReconciledAccounts);
        Assert.Equal(2100L, brl.CostBasisMinorUnits);
        Assert.Equal(2400L, brl.MarkedMinorUnits);
        Assert.Equal(300L, brl.UnrealizedMinorUnits);
        var equity = Assert.Single(brl.Assets, p => p.AssetId == Equity.AssetId);
        Assert.Equal(3m, equity.Quantity);
        Assert.Equal(1500L, equity.CostBasisMinorUnits);
        Assert.Equal(1900L, equity.MarkedMinorUnits);
        Assert.Equal(-100L, Assert.Single(brl.Assets, p => p.AssetId == Fii.AssetId).UnrealizedMinorUnits);
        Assert.Equal(0.125m, Assert.Single(usd.Assets).Quantity);
        Assert.Equal(50L, usd.UnrealizedMinorUnits);
        Assert.Equal(2, brl.Classes.Count);
        Assert.Equal(1900L, Assert.Single(brl.Classes, c => c.AssetClass == "EQUITY").MarkedMinorUnits);
        Assert.Equal(-100L, Assert.Single(brl.Classes, c => c.AssetClass == "FII").UnrealizedMinorUnits);
    }

    [Fact]
    public void Missing_account_withholds_entire_currency_group_even_when_account_expected_empty()
    {
        var expected = Expected();
        expected[1] = new(B, []);
        var report = Build(expected, [Observed()[0], Observed()[2]]);
        Assert.Equal("STATEMENT_MISSING", Assert.Single(report.Accounts, x => x.Scope == B).Status);
        var brl = Assert.Single(report.Portfolios, p => p.Currency == "BRL");
        Assert.Null(brl.MarkedMinorUnits);
        Assert.All(brl.Assets, p => Assert.Null(p.Quantity));
        Assert.Equal(250L, Assert.Single(report.Portfolios, p => p.Currency == "USD").MarkedMinorUnits);
    }

    [Fact]
    public void Explicit_empty_statement_reconciles_zero_not_missing()
    {
        var expected = Expected();
        expected[2] = new(C, []);
        var observed = Observed();
        observed[2] = new(C, At, []);
        var usd = Assert.Single(Build(expected, observed).Portfolios, p => p.Currency == "USD");
        Assert.Equal(0L, usd.CostBasisMinorUnits);
        Assert.Equal(0L, usd.MarkedMinorUnits);
        Assert.Empty(usd.Assets);
    }

    [Fact]
    public void Distinguishes_missing_unexpected_and_mismatched_positions_without_partial_totals()
    {
        var observed = Observed();
        observed[0] = new(A, At, [Equity with { Quantity = 1 }, Crypto]);
        var report = Build(observed: observed);
        var review = Assert.Single(report.Accounts, p => p.Scope == A);
        Assert.Equal("RECONCILIATION_REQUIRED", review.Status);
        Assert.Equal("POSITION_MISSING", Assert.Single(review.Positions, p => p.AssetId == Fii.AssetId).Status);
        Assert.Equal("POSITION_MISMATCH", Assert.Single(review.Positions, p => p.AssetId == Equity.AssetId).Status);
        Assert.Equal("UNEXPECTED_POSITION", Assert.Single(review.Positions, p => p.AssetId == Crypto.AssetId).Status);
        var brl = Assert.Single(report.Portfolios, p => p.Currency == "BRL");
        Assert.Null(brl.CostBasisMinorUnits);
        Assert.Null(brl.UnrealizedMinorUnits);
        Assert.All(brl.Assets, p => Assert.Null(p.MarkedMinorUnits));
        Assert.All(brl.Classes, p => Assert.Null(p.MarkedMinorUnits));
    }

    [Fact]
    public void Rejects_duplicate_allocation_duplicate_assets_wrong_date_and_unexpected_scope()
    {
        var d = Expected(); var s = Observed();
        Assert.Throws<ArgumentException>(() => Build([..d, new(A with { PortfolioId = "SYNTH_B" }, [])], s));
        Assert.Throws<ArgumentException>(() => Build(d, [..s, s[0]]));
        Assert.Throws<ArgumentException>(() => Build(d, [new(A, At.AddDays(-1), []), s[1], s[2]]));
        Assert.Throws<ArgumentException>(() => Build(d, [new(A with { AccountId = "SYNTH_OTHER" }, At, []), s[1], s[2]]));
        Assert.Throws<ArgumentException>(() => Build([new(A, [Equity, Equity]), d[1], d[2]], s));
        Assert.Throws<ArgumentException>(() => Build(d, [new(A, At, [Fii, Fii]), s[1], s[2]]));
    }

    [Fact]
    public void Rejects_nonfictional_identifiers_invalid_numbers_and_class_drift()
    {
        var d = Expected();
        foreach (var position in new[] { Equity with { AssetId = "REAL" }, Equity with { Quantity = 0 },
            Equity with { Quantity = -1 }, Equity with { Quantity = 0.000000001m }, Equity with { CostBasisMinorUnits = -1 },
            Equity with { MarkedMinorUnits = long.MaxValue }, Equity with { AssetClass = "UNKNOWN" },
            Equity with { AssetClass = "FII" } })
            Assert.Throws<ArgumentException>(() => Build([new(A, [position]), d[1], d[2]]));
        Assert.Throws<ArgumentException>(() => Build([new(A with { AccountId = "REAL" }, []), d[1], d[2]]));
    }

    [Fact]
    public void Digest_is_order_independent_but_changes_on_new_declaration_or_revision()
    {
        var d = Expected(); var s = Observed(); var original = Build(d, s);
        var permuted = Build(d.Reverse().Select(x => x with { Positions = x.Positions.Reverse().ToArray() }).ToArray(),
            s.Reverse().Select(x => x with { Positions = x.Positions.Reverse().ToArray() }).ToArray());
        Assert.Equal(original.EvidenceSha256, permuted.EvidenceSha256);
        s[0] = new(A, At, [Equity with { MarkedMinorUnits = 1201 }, Fii]);
        Assert.NotEqual(original.EvidenceSha256, Build(d, s).EvidenceSha256);
        var registry = Registry();
        registry.Edit("SYNTH_A", 1, "Revisada", new(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));
        Assert.NotEqual(original.EvidenceSha256, Build(registry: registry).EvidenceSha256);
        Assert.Equal(2, Assert.Single(Build(registry: registry).Portfolios, p => p.Currency == "BRL").PortfolioVersion);
    }

    [Fact]
    public void Rejects_incomplete_active_portfolio_coverage_and_future_revision()
    {
        var d = Expected();
        Assert.Throws<ArgumentException>(() => Build([d[0], d[1]], []));
        var registry = Registry();
        registry.Edit("SYNTH_A", 1, "Futura", new(2026, 2, 2, 0, 0, 0, TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => Build(registry: registry));
    }
}
