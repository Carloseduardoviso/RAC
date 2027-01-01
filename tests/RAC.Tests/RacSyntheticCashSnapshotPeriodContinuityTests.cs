using System.Security.Cryptography;
using System.Text;
using RAC.Application;
using static RAC.Application.RacPatrimonialCashFlowAudit;
using Review = RAC.Application.RacSyntheticPortfolioCashReview;
using Snapshot = RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Continuity = RAC.Application.RacPatrimonialPeriodContinuity;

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
}
