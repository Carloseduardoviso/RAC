using RAC.Application;
using static RAC.Application.RacPatrimonialCashFlowAudit;

namespace RAC.Tests;

public sealed class RacPatrimonialCashFlowAuditTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddMonths(1);
    private static readonly DateTimeOffset Evaluated = End.AddDays(2);
    private static readonly string Proof = new('A', 64);
    private const string Owner = "fixture-owner";
    private static readonly Account A = new(Owner, "fixture-bank-a", "cash-a", "BRL");
    private static readonly Account B = new(Owner, "fixture-bank-b", "cash-b", "BRL");
    private static readonly Account Usd = new(Owner, "fixture-bank-c", "cash-c", "USD");
    private static readonly AuditRequest Request = new(Owner, Start, End, Evaluated, [A, B, Usd]);

    private static AccountStatement Statement(Account account, long? opening, long? closing, int? count) =>
        new(account, "statement-" + account.AccountId, Proof, Start, End, End.AddDays(1), opening, closing, count);

    private static Movement Entry(Account account, string id, MovementKind kind, long amount, int day, string? transfer = null) =>
        new(account, id, "line-" + id, Proof, Start.AddDays(day), Start.AddDays(day).AddHours(1), kind, amount, transfer);

    private static Movement[] Entries =>
    [
        Entry(A, "deposit", MovementKind.Contribution, 500, 0),
        Entry(A, "out", MovementKind.TransferOut, 2000, 1, "transfer-1"),
        Entry(B, "in", MovementKind.TransferIn, 2000, 2, "transfer-1"),
        Entry(A, "fee", MovementKind.Fee, 100, 3),
        Entry(B, "withdrawal", MovementKind.Withdrawal, 100, 4),
        Entry(B, "dividend", MovementKind.Dividend, 250, 5),
    ];

    private static AccountStatement[] Statements =>
        [Statement(A, 10000, 8400, 3), Statement(B, 500, 2650, 3), Statement(Usd, 100, 100, 0)];

    [Fact]
    public void ConsolidationEliminatesInternalTransfersAndKeepsCurrenciesSeparate()
    {
        var report = Evaluate(Request, Statements, Entries);
        Assert.True(report.Reconciled);
        Assert.Equal("RECONCILED_DECLARED_CASH_FLOW", report.Status);
        Assert.Empty(report.Findings);
        Assert.Equal(3, report.Accounts.Count);
        Assert.Equal(2, report.Currencies.Count);
        Assert.All(report.Accounts, row =>
        {
            Assert.True(row.Reconciled);
            Assert.Equal(0, row.DifferenceMinorUnits);
        });
        var brl = Assert.Single(report.Currencies, x => x.Currency == "BRL");
        Assert.Equal(10500, brl.OpeningMinorUnits);
        Assert.Equal(11050, brl.ClosingMinorUnits);
        Assert.Equal(500, brl.ContributionsMinorUnits);
        Assert.Equal(100, brl.WithdrawalsMinorUnits);
        Assert.Equal(250, brl.DividendsMinorUnits);
        Assert.Equal(100, brl.FeesMinorUnits);
        Assert.Equal(550, brl.NetExternalMinorUnits);
        Assert.Equal(2000, brl.InternalTransferredMinorUnits);
        var usd = Assert.Single(report.Currencies, x => x.Currency == "USD");
        Assert.Equal(100, usd.OpeningMinorUnits);
        Assert.Equal(100, usd.ClosingMinorUnits);
        Assert.Equal(0, usd.NetExternalMinorUnits);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.SpendingAuthorized);
        Assert.False(report.CustodyVerified);
        Assert.Equal(64, report.EvidenceSha256.Length);
    }

    [Fact]
    public void ExternalNetCanBeNegativeWithoutBecomingSpendingAdvice()
    {
        var report = Evaluate(Request with { ExpectedAccounts = [A] }, [Statement(A, 1000, 850, 2)],
            [Entry(A, "fee", MovementKind.Fee, 50, 1), Entry(A, "expense", MovementKind.Expense, 100, 2)]);
        var currency = Assert.Single(report.Currencies);
        Assert.Equal(-150, currency.NetExternalMinorUnits);
        Assert.Equal(100, currency.ExpensesMinorUnits);
        Assert.False(report.SpendingAuthorized);
    }

    [Fact]
    public void IdenticalDuplicatesAndOrderingDoNotChangeDigestOrCounts()
    {
        var one = Evaluate(Request, Statements, Entries);
        var two = Evaluate(Request with { ExpectedAccounts = [Usd, B, A] },
            [.. Statements.Reverse(), Statements[0]], [.. Entries.Reverse(), Entries[0]]);
        Assert.Equal(one.EvidenceSha256, two.EvidenceSha256);
        Assert.Equal(3, Assert.Single(two.Accounts, x => x.Account == A).KnownMovementCount);
        Assert.True(two.Reconciled);
    }

    [Fact]
    public void MissingExpectedStatementAndUnknownBalanceNotZero()
    {
        var report = Evaluate(Request, [Statement(A, 10000, 8400, 3), Statement(B, 500, null, 3)], Entries);
        Assert.False(report.Reconciled);
        Assert.Empty(report.Currencies);
        var missing = Assert.Single(report.Accounts, x => x.Account == Usd);
        Assert.Contains("MISSING_STATEMENT", missing.Findings);
        Assert.Null(missing.StatementClosingMinorUnits);
        Assert.Null(missing.ExpectedClosingMinorUnits);
        var unknown = Assert.Single(report.Accounts, x => x.Account == B);
        Assert.Contains("INCOMPLETE_STATEMENT", unknown.Findings);
        Assert.Null(unknown.StatementClosingMinorUnits);
    }

    [Fact]
    public void MissingNetZeroPairStillFailsDeclaredMovementCount()
    {
        var report = Evaluate(Request with { ExpectedAccounts = [Usd] }, [Statement(Usd, 100, 100, 2)], []);
        Assert.False(report.Reconciled);
        Assert.Empty(report.Currencies);
        Assert.Contains("MOVEMENT_COUNT_MISMATCH", Assert.Single(report.Accounts).Findings);
    }

    [Fact]
    public void TransferMismatchWithLocallyBalancedAccountsStillBlocksConsolidation()
    {
        var altered = Entries.Select(x => x.EvidenceId == "in" ? x with { AmountMinorUnits = 1900 } : x).ToArray();
        var report = Evaluate(Request, [Statement(A, 10000, 8400, 3), Statement(B, 500, 2550, 3),
            Statement(Usd, 100, 100, 0)], altered);
        Assert.False(report.Reconciled);
        Assert.Empty(report.Currencies);
        Assert.Contains("TRANSFER_AMOUNT_MISMATCH:transfer-1", report.Findings);
    }

    [Fact]
    public void MissingOrReversedTransferLegCannotMasqueradeAsExternalCash()
    {
        var without = Evaluate(Request, Statements, Entries.Where(x => x.EvidenceId != "in").ToArray());
        Assert.Empty(without.Currencies);
        Assert.Contains("TRANSFER_LEGS_MISSING_OR_AMBIGUOUS:transfer-1", without.Findings);
        var reversed = Entries.Select(x => x.EvidenceId == "in" ?
            x with { BookedUtc = Start, AvailableUtc = Start.AddHours(1) } : x).ToArray();
        var wrongOrder = Evaluate(Request, Statements, reversed);
        Assert.Contains("TRANSFER_CHRONOLOGY_INVALID:transfer-1", wrongOrder.Findings);
        Assert.Empty(wrongOrder.Currencies);
    }

    [Fact]
    public void CrossCurrencyAndSameAccountTransfersAreRejectedEvenWithTwoLegs()
    {
        var crossCurrency = Evaluate(Request, Statements, Entries.Select(x => x.EvidenceId == "in" ?
            x with { Account = Usd } : x).ToArray());
        Assert.Contains("TRANSFER_SCOPE_MISMATCH:transfer-1", crossCurrency.Findings);
        Assert.Empty(crossCurrency.Currencies);
        var sameAccount = Evaluate(Request, Statements, Entries.Select(x => x.EvidenceId == "in" ?
            x with { Account = A } : x).ToArray());
        Assert.Contains("TRANSFER_SCOPE_MISMATCH:transfer-1", sameAccount.Findings);
        Assert.Empty(sameAccount.Currencies);
    }

    [Fact]
    public void DuplicateFinancialIdentifiersAndSourceLinesDoNotProduceTotals()
    {
        var duplicate = Entries[0] with { EvidenceId = "new-id" };
        var conflict = Evaluate(Request, Statements, [.. Entries, duplicate]);
        Assert.False(conflict.Reconciled);
        Assert.Empty(conflict.Currencies);
        Assert.Contains("CONFLICTING_SOURCE_LINE", conflict.Findings);

        var conflictingId = Entries[0] with { AmountMinorUnits = 999 };
        var conflict2 = Evaluate(Request, Statements, [.. Entries, conflictingId]);
        Assert.Contains("CONFLICTING_EVIDENCE_ID", conflict2.Findings);
        Assert.Empty(conflict2.Currencies);

        var changedStatement = Statements[0] with { ClosingMinorUnits = 999 };
        var conflict3 = Evaluate(Request, [.. Statements, changedStatement], Entries);
        Assert.Contains("CONFLICTING_STATEMENT", Assert.Single(conflict3.Accounts, x => x.Account == A).Findings);
        Assert.Empty(conflict3.Currencies);
    }

    [Fact]
    public void StatementBalanceMismatchAndNegativeIntermediateBalanceRemainVisible()
    {
        var mismatch = Evaluate(Request, [Statement(A, 10000, 8401, 3), Statement(B, 500, 2650, 3),
            Statement(Usd, 100, 100, 0)], Entries);
        var row = Assert.Single(mismatch.Accounts, x => x.Account == A);
        Assert.Contains("CLOSING_BALANCE_MISMATCH", row.Findings);
        Assert.Equal(-1, row.DifferenceMinorUnits);
        Assert.Empty(mismatch.Currencies);

        var negative = Evaluate(Request with { ExpectedAccounts = [A] }, [Statement(A, 10, 20, 2)],
            [Entry(A, "fee", MovementKind.Fee, 20, 1), Entry(A, "deposit", MovementKind.Contribution, 30, 2)]);
        Assert.Contains("NEGATIVE_INTERMEDIATE_BALANCE", Assert.Single(negative.Accounts).Findings);
        Assert.Empty(negative.Currencies);
    }

    [Fact]
    public void SameTimestampMovementsDoNotInventIntraTimestampOverdraft()
    {
        var report = Evaluate(Request with { ExpectedAccounts = [A] }, [Statement(A, 0, 0, 2)],
            [Entry(A, "a-fee", MovementKind.Fee, 100, 1),
             Entry(A, "z-deposit", MovementKind.Contribution, 100, 1)]);
        Assert.True(report.Reconciled);
        Assert.Equal(0, Assert.Single(report.Currencies).NetExternalMinorUnits);
        Assert.DoesNotContain("NEGATIVE_INTERMEDIATE_BALANCE", Assert.Single(report.Accounts).Findings);
    }
    [Fact]
    public void AvailabilityCutoffKeepsFutureRecordOutsideDigestAndReport()
    {
        var future = Entry(A, "future", MovementKind.Contribution, 1000, 3) with { AvailableUtc = Evaluated.AddSeconds(1) };
        var one = Evaluate(Request, Statements, Entries);
        var two = Evaluate(Request, Statements, [.. Entries, future]);
        Assert.Equal(one.EvidenceSha256, two.EvidenceSha256);
        Assert.Equal(3, Assert.Single(two.Accounts, x => x.Account == A).KnownMovementCount);
        Assert.True(two.Reconciled);
    }

    [Fact]
    public void OffsetEquivalentTimesAndCutoffInclusiveRemainDeterministic()
    {
        var late = Entries[0] with { AvailableUtc = Evaluated };
        var observations = Entries.Select(x => x.EvidenceId == late.EvidenceId ? late : x).ToArray();
        var baseline = Evaluate(Request, Statements, observations);
        var offset = TimeSpan.FromHours(-4);
        var alternate = Evaluate(Request with { StartUtc = Start.ToOffset(offset), EndUtc = End.ToOffset(offset),
            EvaluatedUtc = Evaluated.ToOffset(offset) },
            Statements.Select(x => x with { PeriodStartUtc = x.PeriodStartUtc.ToOffset(offset),
                PeriodEndUtc = x.PeriodEndUtc.ToOffset(offset), AvailableUtc = x.AvailableUtc.ToOffset(offset) }).ToArray(),
            observations.Select(x => x with { BookedUtc = x.BookedUtc.ToOffset(offset),
                AvailableUtc = x.AvailableUtc.ToOffset(offset) }).ToArray());
        Assert.True(baseline.Reconciled);
        Assert.Equal(baseline.EvidenceSha256, alternate.EvidenceSha256);
    }
    [Fact]
    public void InvalidScopePeriodCurrencyOrMovementIsRejectedBeforeDisclosure()
    {
        var good = Entries[0];
        Movement[] invalid =
        [
            good with { Account = A with { OwnerId = "other-owner" } },
            good with { Account = A with { OwnerId = "other-owner" }, AvailableUtc = Evaluated.AddDays(1) },
            good with { Account = A with { Currency = "EUR" } },
            good with { BookedUtc = End, AvailableUtc = End.AddSeconds(1) },
            good with { AmountMinorUnits = 0 },
            good with { SourceEvidenceSha256 = "invalid" },
            good with { TransferId = "unexpected" },
            good with { Kind = MovementKind.TransferOut },
            good with { AvailableUtc = good.BookedUtc.AddSeconds(-1) }
        ];
        foreach (var entry in invalid)
            Assert.Throws<ArgumentException>(() => Evaluate(Request, Statements, [entry]));
        Assert.Throws<ArgumentException>(() => Evaluate(Request with { ExpectedAccounts = [A, A] }, Statements, Entries));
        Assert.Throws<ArgumentException>(() => Evaluate(Request with { EvaluatedUtc = End.AddSeconds(-1) }, Statements, Entries));
        Assert.Throws<ArgumentException>(() => Evaluate(Request, [Statements[0] with { AvailableUtc = End.AddSeconds(-1) }], []));
    }
}
