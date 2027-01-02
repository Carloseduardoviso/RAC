using System.Security.Cryptography;
using System.Text;
using RAC.Application;
using static RAC.Application.RacPatrimonialCashFlowAudit;
using Review = RAC.Application.RacSyntheticPortfolioCashReview;
using Snapshot = RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Continuity = RAC.Application.RacPatrimonialPeriodContinuity;
using Bridge = RAC.Application.RacSyntheticCashSnapshotPeriodContinuity;

namespace RAC.Tests;

/// <summary>Test-only pairing of explicit fictional declarations. The independent audit
/// uses separately supplied evidence IDs and exact CSV digest, not the importer's
/// generated IDs. No production adapter or authenticated provenance is implied.</summary>
public sealed class RacSyntheticCashSnapshotPeriodContinuityTests
{
    private static readonly DateTimeOffset Jan = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Feb = Jan.AddMonths(1);
    private static readonly DateTimeOffset Mar = Jan.AddMonths(2);
    private static readonly Review.ExpectedAccount A = new("SYNTH_PORTFOLIO", "SYNTH_BANK", "SYNTH_A", "BRL");
    private static readonly Review.ExpectedAccount B = new("SYNTH_PORTFOLIO", "SYNTH_BANK", "SYNTH_B", "BRL");
    private static readonly Review.ExpectedAccount Usd = new("SYNTH_PORTFOLIO", "SYNTH_BANK", "SYNTH_USD", "USD");
    private static readonly Review.ExpectedAccount[] Scopes = [A, B, Usd];

    private sealed record Declared(string Csv, AccountStatement Statement, Movement? Entry);
    private static Account Native(Review.ExpectedAccount scope) =>
        new("synth_owner", scope.InstitutionId.ToLowerInvariant(), scope.AccountId.ToLowerInvariant(), scope.Currency);

    private static Declared Bind(string csv, Review.ExpectedAccount scope, DateTimeOffset start,
        string statementId, long opening, long closing,
        string? movementId = null, string? lineId = null, MovementKind kind = MovementKind.Contribution,
        long amount = 0)
    {
        // The IDs and accounting metadata are separately declared by the fictional test author.
        // Only the source digest is computed from CSV bytes.
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv)));
        var native = Native(scope);
        var end = start.AddMonths(1);
        var count = movementId is null ? 0 : 1;
        var statement = new AccountStatement(native, statementId, digest, start, end, end, opening, closing, count);
        var movement = movementId is null ? null : new Movement(native, movementId, lineId!, digest,
            start.AddDays(4), end, kind, amount, null);
        var imported = RacSyntheticStatementImport.Evaluate(csv);
        var row = Assert.Single(imported.Accounts);
        Assert.True(imported.Reconciled);
        Assert.Equal(native, row.Account);
        Assert.Equal(start, imported.StartUtc);
        Assert.Equal(end, imported.EndUtc);
        Assert.Equal(opening, row.StatementOpeningMinorUnits);
        Assert.Equal(closing, row.StatementClosingMinorUnits);
        Assert.Equal(count, row.ExpectedMovementCount);
        Assert.Equal(count, row.KnownMovementCount);
        var values = Assert.Single(imported.Currencies);
        Assert.Equal(kind == MovementKind.Contribution ? amount : 0, values.ContributionsMinorUnits);
        Assert.Equal(kind == MovementKind.Expense ? amount : 0, values.ExpensesMinorUnits);
        return new(csv, statement, movement);
    }

    private static string Csv(Review.ExpectedAccount scope, string datesAndAmounts, string? row = null) =>
        "source,account,currency,start,end,opening,closing,count\n" +
        $"{scope.InstitutionId},{scope.AccountId},{scope.Currency},{datesAndAmounts}\n" +
        "line,booked,kind,amount" + (row is null ? "" : "\n" + row);

    private static Snapshot RestoreWindow(DateTimeOffset start, params Declared[] input)
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_PORTFOLIO", "Fictional portfolio", Jan);
        var snapshot = Snapshot.Create(registry, DateOnly.FromDateTime(start.UtcDateTime),
            DateOnly.FromDateTime(start.AddMonths(1).UtcDateTime), Scopes,
            input.Select(x => x.Csv).ToArray());
        using var stream = new MemoryStream();
        snapshot.Save(stream);
        stream.Position = 0;
        var restored = Snapshot.Load(stream);
        Assert.Equal(snapshot.SnapshotSha256, restored.SnapshotSha256);
        Assert.True(restored.Report.Complete);
        Assert.False(restored.Report.TradingAuthorized);
        Assert.False(restored.Report.TransferAuthorized);
        Assert.False(restored.Report.CustodyVerified);
        Assert.Equal(Scopes.OrderBy(x => x.Currency).ThenBy(x => x.AccountId),
            restored.Report.Accounts.Select(x => x.Scope));
        foreach (var declaration in input)
        {
            var imported = RacSyntheticStatementImport.Evaluate(declaration.Csv);
            var actual = Assert.Single(restored.Report.Accounts,
                row => Native(row.Scope) == declaration.Statement.Account);
            Assert.Equal(imported.EvidenceSha256, actual.EvidenceSha256);
            Assert.Equal(declaration.Statement.SourceEvidenceSha256,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(declaration.Csv))));
        }
        Assert.All(restored.Report.Portfolios, row =>
        {
            Assert.Equal("SYNTH_PORTFOLIO", row.PortfolioId);
            Assert.Equal(1, row.PortfolioVersion);
        });
        return restored;
    }

    private static Continuity.MonthInput Month(DateTimeOffset start, params Declared[] input) =>
        new(start, input.Select(x => x.Statement).ToArray(),
            input.Where(x => x.Entry is not null).Select(x => x.Entry!).ToArray());

    private static void NoAuthority(Continuity.Report report)
    {
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.SpendingAuthorized);
        Assert.False(report.CustodyVerified);
        Assert.False(report.RealBalancesVerified);
        Assert.False(report.ReturnGuaranteed);
    }

    private static void MatchMonth(Snapshot snapshot, Continuity.MonthRow month)
    {
        Assert.Equal(snapshot.Report.Start, DateOnly.FromDateTime(month.StartUtc.UtcDateTime));
        Assert.Equal(snapshot.Report.End, DateOnly.FromDateTime(month.EndUtc.UtcDateTime));
        Assert.Equal(snapshot.Report.Portfolios.Count, month.Currencies.Count);
        foreach (var portfolio in snapshot.Report.Portfolios)
        {
            var native = Assert.Single(month.Currencies, x => x.Currency == portfolio.Currency);
            Assert.Equal(portfolio.OpeningMinorUnits, native.OpeningMinorUnits);
            Assert.Equal(portfolio.ClosingMinorUnits, native.ClosingMinorUnits);
            Assert.Equal(portfolio.ContributionsMinorUnits, native.ContributionsMinorUnits);
            Assert.Equal(portfolio.ExpensesMinorUnits, native.ExpensesMinorUnits);
        }
    }

    [Fact]
    public void Explicit_fictional_declarations_match_restored_monthly_snapshots_but_compensating_accounts_fail_continuity()
    {
        var january = new[]
        {
            Bind(Csv(A, "2026-01-01,2026-02-01,100,150,1", "SYNTH_JAN_A,2026-01-05,Contribution,50"),
                A, Jan, "statement-jan-a", 100, 150, "movement-jan-a", "synth_jan_a", amount: 50),
            Bind(Csv(B, "2026-01-01,2026-02-01,200,200,0"), B, Jan, "statement-jan-b", 200, 200),
            Bind(Csv(Usd, "2026-01-01,2026-02-01,0,0,0"), Usd, Jan, "statement-jan-usd", 0, 0)
        };
        var february = new[]
        {
            Bind(Csv(A, "2026-02-01,2026-03-01,150,120,1", "SYNTH_FEB_A,2026-02-05,Expense,30"),
                A, Feb, "statement-feb-a", 150, 120, "movement-feb-a", "synth_feb_a", MovementKind.Expense, 30),
            Bind(Csv(B, "2026-02-01,2026-03-01,200,200,0"), B, Feb, "statement-feb-b", 200, 200),
            Bind(Csv(Usd, "2026-02-01,2026-03-01,0,0,0"), Usd, Feb, "statement-feb-usd", 0, 0)
        };
        var first = RestoreWindow(Jan, january);
        var second = RestoreWindow(Feb, february);
        var request = new Continuity.Request("SYNTHETIC_PAPER", "synth_owner", Jan, 2, Mar,
            Scopes.Select(Native).ToArray());
        var valid = Continuity.Evaluate(request, [Month(Jan, january), Month(Feb, february)]);
        Assert.True(valid.Reconciled);
        Assert.Equal(2, valid.Months.Count);
        MatchMonth(first, valid.Months[0]);
        MatchMonth(second, valid.Months[1]);
        Assert.Equal(0L, Assert.Single(valid.Currencies, x => x.Currency == "USD").ClosingMinorUnits);
        NoAuthority(valid);

        // Individually and in aggregate the second month balances, while
        // the independently scoped continuity fails.
        var shifted = new[]
        {
            Bind(Csv(A, "2026-02-01,2026-03-01,160,130,1", "SYNTH_FEB_A,2026-02-05,Expense,30"),
                A, Feb, "statement-feb-a", 160, 130, "movement-feb-a", "synth_feb_a", MovementKind.Expense, 30),
            Bind(Csv(B, "2026-02-01,2026-03-01,190,190,0"), B, Feb, "statement-feb-b", 190, 190),
            february[2]
        };
        var shiftedSnapshot = RestoreWindow(Feb, shifted);
        Assert.Equal(second.Report.Portfolios.ToArray(), shiftedSnapshot.Report.Portfolios.ToArray());
        Assert.NotEqual(second.SnapshotSha256, shiftedSnapshot.SnapshotSha256);
        var rejected = Continuity.Evaluate(request, [Month(Jan, january), Month(Feb, shifted)]);
        Assert.False(rejected.Reconciled);
        Assert.Contains("ACCOUNT_CONTINUITY_MISMATCH", rejected.Findings);
        Assert.Empty(rejected.Months);
        Assert.Empty(rejected.Currencies);
        Assert.Null(rejected.EvidenceSha256);
        NoAuthority(rejected);
    }

    private static (Snapshot First, Snapshot Second, Continuity.MonthInput JanInput,
        Continuity.MonthInput FebInput, Continuity.Request Request) BoundFixture(bool compensated = false)
    {
        var january = new[]
        {
            Bind(Csv(A, "2026-01-01,2026-02-01,100,150,1", "SYNTH_JAN_A,2026-01-05,Contribution,50"),
                A, Jan, "statement-jan-a", 100, 150, "movement-jan-a", "synth_jan_a", amount: 50),
            Bind(Csv(B, "2026-01-01,2026-02-01,200,200,0"), B, Jan, "statement-jan-b", 200, 200),
            Bind(Csv(Usd, "2026-01-01,2026-02-01,0,0,0"), Usd, Jan, "statement-jan-usd", 0, 0)
        };
        var february = new[]
        {
            Bind(Csv(A, compensated ? "2026-02-01,2026-03-01,160,130,1" : "2026-02-01,2026-03-01,150,120,1",
                "SYNTH_FEB_A,2026-02-05,Expense,30"), A, Feb, "statement-feb-a",
                compensated ? 160 : 150, compensated ? 130 : 120, "movement-feb-a", "synth_feb_a", MovementKind.Expense, 30),
            Bind(Csv(B, compensated ? "2026-02-01,2026-03-01,190,190,0" : "2026-02-01,2026-03-01,200,200,0"),
                B, Feb, "statement-feb-b", compensated ? 190 : 200, compensated ? 190 : 200),
            Bind(Csv(Usd, "2026-02-01,2026-03-01,0,0,0"), Usd, Feb, "statement-feb-usd", 0, 0)
        };
        return (RestoreWindow(Jan, january), RestoreWindow(Feb, february), Month(Jan, january),
            Month(Feb, february), new Continuity.Request("SYNTHETIC_PAPER", "synth_owner", Jan, 2, Mar, Scopes.Select(Native).ToArray()));
    }

    [Fact]
    public void Bound_review_reuses_exact_snapshot_rows_and_declared_evidence_without_authority()
    {
        var f = BoundFixture();
        var result = Bridge.Evaluate(f.Request, [new(f.Second, f.FebInput), new(f.First, f.JanInput)]);
        Assert.True(result.Continuity.Reconciled);
        MatchMonth(f.First, result.Continuity.Months[0]);
        MatchMonth(f.Second, result.Continuity.Months[1]);
        Assert.Equal(0L, Assert.Single(result.Continuity.Currencies, x => x.Currency == "USD").ClosingMinorUnits);
        Assert.Equal(new[] { f.First.SnapshotSha256, f.Second.SnapshotSha256 }, result.Months.Select(m => m.SnapshotSha256));
        Assert.Matches("^[A-F0-9]{64}$", result.BindingSha256!);
        NoAuthority(result.Continuity);
        Assert.False(result.IndependentEvidenceAuthenticated);
        var reordered = Bridge.Evaluate(f.Request, [new(f.First, f.JanInput with { Statements = f.JanInput.Statements.Reverse().ToArray() }),
            new(f.Second, f.FebInput)]);
        Assert.Equal(result.BindingSha256, reordered.BindingSha256);
        var alternative = f.JanInput with { Movements = [f.JanInput.Movements[0] with { EvidenceId = "declared-receipt" }] };
        Assert.NotEqual(result.BindingSha256, Bridge.Evaluate(f.Request, [new(f.First, alternative), new(f.Second, f.FebInput)]).BindingSha256);
    }

    [Fact]
    public void Changed_declaration_is_rejected_even_when_its_financial_aggregates_are_unchanged()
    {
        var f = BoundFixture();
        var movement = Assert.Single(f.JanInput.Movements);
        foreach (var changed in new[]
        {
            movement with { SourceLineId = "different-line" },
            movement with { BookedUtc = movement.BookedUtc.AddDays(1) },
            movement with { SourceEvidenceSha256 = new string('A', 64) },
            movement with { EvidenceId = "synth_mov_1" }
        })
        {
            var changedMonth = f.JanInput with { Movements = [changed] };
            Assert.Throws<ArgumentException>(() => Bridge.Evaluate(f.Request, [new(f.First, changedMonth), new(f.Second, f.FebInput)]));
        }
        // A missing or duplicated receipt cannot preserve exact source-row coverage.
        foreach (var invalid in new[] { f.JanInput with { Movements = [] },
            f.JanInput with { Movements = [movement, movement] },
            f.JanInput with { Statements = f.JanInput.Statements.Skip(1).ToArray() } })
            Assert.Throws<ArgumentException>(() => Bridge.Evaluate(f.Request, [new(f.First, invalid), new(f.Second, f.FebInput)]));
    }

    [Fact]
    public void Bound_compensated_month_preserves_existing_continuity_block()
    {
        var f = BoundFixture(compensated: true);
        var result = Bridge.Evaluate(f.Request, [new(f.First, f.JanInput), new(f.Second, f.FebInput)]);
        Assert.False(result.Continuity.Reconciled);
        Assert.Contains("ACCOUNT_CONTINUITY_MISMATCH", result.Continuity.Findings);
        Assert.Empty(result.Continuity.Months);
        Assert.Null(result.BindingSha256);
        Assert.False(result.IndependentEvidenceAuthenticated);
        NoAuthority(result.Continuity);
    }

    [Fact]
    public void Bound_review_requires_the_exact_period_and_complete_native_account_scope()
    {
        var f = BoundFixture();
        Assert.Throws<ArgumentException>(() => Bridge.Evaluate(f.Request, [new(f.First, f.JanInput), new(f.First, f.FebInput)]));
        Assert.Throws<ArgumentException>(() => Bridge.Evaluate(f.Request with { ExpectedAccounts = [Native(A), Native(B)] },
            [new(f.First, f.JanInput), new(f.Second, f.FebInput)]));
        Assert.Throws<ArgumentException>(() => Bridge.Evaluate(f.Request, [new(f.First, f.JanInput)]));
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_PORTFOLIO", "Fictional portfolio", Jan);
        var partial = Snapshot.Create(registry, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), Scopes, []);
        Assert.False(partial.Report.Complete);
        Assert.Throws<ArgumentException>(() => Bridge.Evaluate(f.Request, [new(partial, f.JanInput), new(f.Second, f.FebInput)]));
    }
}
