using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacPatrimonialCashFlowAudit;

namespace RAC.Tests;

public sealed class RacPatrimonialTransferBridgeTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Middle = Start.AddMonths(1);
    private static readonly DateTimeOffset End = Start.AddMonths(2);
    private static readonly DateTimeOffset At = End.AddDays(2);
    private const string Owner = "fixture-owner";
    private static readonly Account A = new(Owner, "fixture-bank-a", "cash-a", "BRL");
    private static readonly Account B = new(Owner, "fixture-bank-b", "cash-b", "BRL");
    private static readonly Account UsdA = new(Owner, "fixture-bank-c", "usd-a", "USD");
    private static readonly Account UsdB = new(Owner, "fixture-bank-d", "usd-b", "USD");
    private static readonly string Sha = new('A', 64);
    private static RacPatrimonialPeriodContinuity.Request Request() =>
        new(RacPatrimonialSimulation.SyntheticMode, Owner, Start, 2, At, [A, B, UsdA, UsdB]);
    private static Movement Leg(Account account, bool debit, string id, DateTimeOffset booked,
        long amount = 100, string transfer = "fixture-transfer") =>
        new(account, id, "line-" + id, Sha, booked, booked.AddHours(1),
            debit ? MovementKind.TransferOut : MovementKind.TransferIn, amount, transfer);
    private static Movement Out() => Leg(A, true, "out", Middle.AddHours(-1));
    private static Movement In() => Leg(B, false, "in", Middle);
    private static dynamic Bridge(Movement[] rows, RacPatrimonialPeriodContinuity.Request? request = null)
    {
        // Missing contract is an intentional RED assertion, not compilation failure.
        var type = typeof(RacPatrimonialCashFlowAudit).Assembly.GetType("RAC.Application.RacPatrimonialTransferBridge");
        Assert.True(type is not null, "Missing isolated transfer-in-transit bridge contract");
        try
        {
            return type!.GetMethod("Evaluate")!.Invoke(null, [request ?? Request(), rows])!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
    private static dynamic Month(dynamic report, DateTimeOffset start, string currency)
    {
        foreach (dynamic row in report.Months)
            if ((DateTimeOffset)row.StartUtc == start && (string)row.Currency == currency)
                return row;
        throw new InvalidOperationException("Expected month/currency row not found");
    }
    private static void Amounts(dynamic row, long opening, long sent, long received, long closing)
    {
        Assert.Equal(opening, (long)row.OpeningTransitMinorUnits);
        Assert.Equal(sent, (long)row.SentMinorUnits);
        Assert.Equal(received, (long)row.ReceivedMinorUnits);
        Assert.Equal(closing, (long)row.ClosingTransitMinorUnits);
    }
    private static void NoAuthority(dynamic report)
    {
        Assert.False((bool)report.CashReconciled);
        Assert.False((bool)report.CustodyVerified);
        Assert.False((bool)report.RealBalancesVerified);
        Assert.False((bool)report.TransferAuthorized);
        Assert.False((bool)report.TradingAuthorized);
        Assert.False((bool)report.SpendingAuthorized);
    }
    private static void Blocked(dynamic report, string reason)
    {
        Assert.False((bool)report.PairsMatched);
        Assert.Equal(reason, (string)report.Reason);
        Assert.Empty((System.Collections.IEnumerable)report.Months);
        Assert.Empty((System.Collections.IEnumerable)report.Pairs);
        Assert.Null((string?)report.EvidenceSha256);
        NoAuthority(report);
        var json = JsonSerializer.Serialize((object)report);
        Assert.DoesNotContain("fixture-bank", json);
        Assert.DoesNotContain("cash-a", json);
    }

    [Fact]
    public void CrossMonthPairCreatesSeparateTransitStockOnly()
    {
        dynamic report = Bridge([Out(), In()]);
        Assert.True((bool)report.PairsMatched);
        Assert.Equal(1, (int)report.Pairs.Count);
        Assert.Equal(4, (int)report.Months.Count);
        Amounts(Month(report, Start, "BRL"), 0, 100, 0, 100);
        Amounts(Month(report, Middle, "BRL"), 100, 0, 100, 0);
        Amounts(Month(report, Start, "USD"), 0, 0, 0, 0);
        Amounts(Month(report, Middle, "USD"), 0, 0, 0, 0);
        Assert.Equal("fixture-transfer", (string)report.Pairs[0].TransferId);
        Assert.Equal(Middle.AddHours(-1), (DateTimeOffset)report.Pairs[0].DebitBookedUtc);
        Assert.Equal(Middle, (DateTimeOffset)report.Pairs[0].CreditBookedUtc);
        Assert.Matches("^[A-F0-9]{64}$", (string)report.EvidenceSha256);
        NoAuthority(report);
    }

    [Fact]
    public void MultiCurrencyAndSameMonthPairsNeverNetAcrossCurrencies()
    {
        var usdOut = Leg(UsdA, true, "usd-out", Start.AddDays(1), 90, "usd-transfer");
        var usdIn = Leg(UsdB, false, "usd-in", Start.AddDays(3), 90, "usd-transfer");
        dynamic report = Bridge([Out(), In(), usdOut, usdIn]);
        Assert.True((bool)report.PairsMatched);
        Amounts(Month(report, Start, "USD"), 0, 90, 90, 0);
        Amounts(Month(report, Middle, "USD"), 0, 0, 0, 0);
        Amounts(Month(report, Start, "BRL"), 0, 100, 0, 100);
    }

    [Fact]
    public void MultipleCrossMonthPairsCarryExactlyOnce()
    {
        var secondOut = Leg(A, true, "second-out", Start.AddDays(15), 250, "other-transfer");
        var secondIn = Leg(B, false, "second-in", Middle.AddDays(3), 250, "other-transfer");
        dynamic report = Bridge([In(), secondOut, Out(), secondIn]);
        Assert.True((bool)report.PairsMatched);
        Amounts(Month(report, Start, "BRL"), 0, 350, 0, 350);
        Amounts(Month(report, Middle, "BRL"), 350, 0, 350, 0);
        Assert.Equal(2, (int)report.Pairs.Count);
    }

    [Fact]
    public void ExactDuplicatesAndCanonicalUtcReplayAreIdempotent()
    {
        var debit = Out();
        var credit = In();
        dynamic original = Bridge([debit, credit]);
        var offset = TimeSpan.FromHours(-4);
        dynamic shuffled = Bridge([credit, debit with { BookedUtc = debit.BookedUtc.ToOffset(offset),
            AvailableUtc = debit.AvailableUtc.ToOffset(offset) }, debit],
            Request() with { ExpectedAccounts = [UsdB, B, UsdA, A], StartUtc = Start.ToOffset(offset) });
        Assert.Equal(JsonSerializer.Serialize((object)original), JsonSerializer.Serialize((object)shuffled));
    }

    [Fact]
    public void MissingOrUnavailableCounterpartNeverInventsTransitOrPublishPartialValues()
    {
        Blocked(Bridge([Out()]), "TRANSFER_LEGS_MISSING_OR_AMBIGUOUS");
        Blocked(Bridge([In()]), "TRANSFER_LEGS_MISSING_OR_AMBIGUOUS");
        Blocked(Bridge([Out(), In() with { AvailableUtc = At.AddTicks(1) }]), "TRANSFER_LEGS_MISSING_OR_AMBIGUOUS");
        var otherOut = Leg(A, true, "out-invalid", Start.AddDays(2), 10, "incomplete");
        Blocked(Bridge([Out(), In(), otherOut]), "TRANSFER_LEGS_MISSING_OR_AMBIGUOUS");
    }

    [Fact]
    public void SameAccountCrossCurrencyAmountMismatchAndCreditBeforeDebitBlock()
    {
        Blocked(Bridge([Out(), In() with { Account = A }]), "TRANSFER_SCOPE_MISMATCH");
        Blocked(Bridge([Out(), In() with { Account = UsdA }]), "TRANSFER_SCOPE_MISMATCH");
        Blocked(Bridge([Out(), In() with { AmountMinorUnits = 101 }]), "TRANSFER_AMOUNT_MISMATCH");
        Blocked(Bridge([Out(), In() with { BookedUtc = Start.AddDays(2) }]), "TRANSFER_CHRONOLOGY_INVALID");
    }

    [Fact]
    public void ReusedEvidenceAndSourceLineCannotDisguiseAnIndependentLeg()
    {
        var secondOut = Leg(A, true, "other-out", Start.AddDays(5), 100, "second");
        var secondIn = Leg(B, false, "other-in", Middle.AddDays(5), 100, "second");
        Blocked(Bridge([Out(), In(), secondOut with { EvidenceId = Out().EvidenceId }, secondIn]),
            "CONFLICTING_EVIDENCE_ID");
        Blocked(Bridge([Out(), In(), secondOut with { SourceLineId = Out().SourceLineId }, secondIn]),
            "CONFLICTING_SOURCE_LINE");
        Blocked(Bridge([Out(), In(), secondOut with { TransferId = Out().TransferId }]),
            "TRANSFER_LEGS_MISSING_OR_AMBIGUOUS");
    }

    [Fact]
    public void UnavailablePayloadCannotChangePreviousDigestButForeignScopeAlwaysFails()
    {
        dynamic original = Bridge([Out(), In()]);
        var unavailable = Leg(A, true, "future", Start.AddDays(2), -1, "future") with
        { AvailableUtc = At.AddTicks(1), SourceEvidenceSha256 = "invalid" };
        dynamic prior = Bridge([Out(), In(), unavailable]);
        Assert.Equal(JsonSerializer.Serialize((object)original), JsonSerializer.Serialize((object)prior));
        Assert.Throws<ArgumentException>(() => Bridge([Out(), In(), unavailable with
        { Account = A with { OwnerId = "foreign-owner" } }]));
    }

    [Fact]
    public void InvalidBoundaryAndNonTransferLegsRefuseWithoutPartialTotals()
    {
        Blocked(Bridge([Out() with { BookedUtc = Start.AddTicks(-1) }, In()]), "INVALID_TRANSFER_LEG");
        Blocked(Bridge([Out(), In() with { BookedUtc = End, AvailableUtc = End.AddHours(1) }]), "INVALID_TRANSFER_LEG");
        Blocked(Bridge([Out(), In() with { Kind = MovementKind.Contribution }]), "INVALID_TRANSFER_LEG");
        Blocked(Bridge([Out() with { AmountMinorUnits = 0 }, In()]), "INVALID_TRANSFER_LEG");
        Assert.Throws<ArgumentException>(() => Bridge([Out(), In()], Request() with { Mode = "REAL" }));
        Assert.Throws<ArgumentException>(() => Bridge([Out(), In()], Request() with { ExpectedAccounts = [A, A, B] }));
        Assert.Throws<ArgumentException>(() => Bridge([Out(), In()], Request() with { EvaluatedUtc = End.AddTicks(-1) }));
    }

    [Fact]
    public void LegacyMonthlyCashAuditRemainsBlockedEvenAfterTransferBridgeMatched()
    {
        var req = Request() with { ExpectedAccounts = [A, B] };
        dynamic bridge = Bridge([Out(), In()], req);
        Assert.True((bool)bridge.PairsMatched);
        Assert.False((bool)bridge.CashReconciled);
        AccountStatement Statement(Account account, DateTimeOffset start, long opening, long closing, int count) =>
            new(account, "stmt-" + start.ToString("yyyyMM") + "-" + account.AccountId, Sha,
                start, start.AddMonths(1), start.AddMonths(1).AddDays(1), opening, closing, count);
        var rows = new RacPatrimonialPeriodContinuity.MonthInput[]
        {
            new(Start, [Statement(A, Start, 1000, 900, 1), Statement(B, Start, 500, 500, 0)], [Out()]),
            new(Middle, [Statement(A, Middle, 900, 900, 0), Statement(B, Middle, 500, 600, 1)], [In()])
        };
        var legacy = RacPatrimonialPeriodContinuity.Evaluate(req, rows);
        Assert.False(legacy.Reconciled);
        Assert.Contains("MONTH_RECONCILIATION_REQUIRED", legacy.Findings);
        Assert.Empty(legacy.Months);
    }
}
