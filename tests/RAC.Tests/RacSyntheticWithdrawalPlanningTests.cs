using System.Text.Json;
using RAC.Application;
using Plan = RAC.Application.RacSyntheticWithdrawalPlanning;

namespace RAC.Tests;

public sealed class RacSyntheticWithdrawalPlanningTests
{
    private static readonly DateTimeOffset AsOf = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 22);
    private static readonly DateOnly End = Today.AddDays(10);
    private static readonly TimeSpan Age = TimeSpan.FromHours(1);
    private static readonly RacTreasuryAccount Account = new("synthetic-broker", "synthetic-account", "BRL", 1000m, 1000m, AsOf);
    private static readonly RacTreasuryCommitment Reserve = new("synthetic-reserve", Account.BrokerId, Account.AccountId, "BRL", "synthetic-portfolio", 300m, "RESERVE");
    private static readonly RacTreasuryCommitment Commitment = new("synthetic-commitment", Account.BrokerId, Account.AccountId, "BRL", "synthetic-portfolio", 200m, "COMMITMENT");
    private static readonly Plan.Request Request = new(Account.BrokerId, Account.AccountId, "BRL", End, true);
    private static readonly Plan.Assumption First = new("synthetic-first", Today, 100m);
    private static readonly Plan.Assumption Second = new("synthetic-second", Today.AddDays(3), 200m);

    private static Plan.Result Evaluate(IReadOnlyList<Plan.Assumption> assumptions) =>
        Plan.Evaluate(Request, Account, [Reserve, Commitment], assumptions, AsOf, Age);

    private static void AssertNoAuthority(Plan.Result result)
    {
        Assert.False(result.WithdrawalAuthorized);
        Assert.False(result.TransferAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.RecommendationProvided);
        Assert.False(result.IndependentEvidenceAuthenticated);
    }

    private static void AssertBlocked(Plan.Result result, string status)
    {
        Assert.Equal(status, result.Status);
        Assert.Null(result.DeclaredHeadroom);
        Assert.Null(result.TotalHypotheticalAmount);
        Assert.Null(result.RemainingHypotheticalHeadroom);
        Assert.Empty(result.Days);
        AssertNoAuthority(result);
    }

    [Fact]
    public void AggregatesOnlyDeclaredHypotheticalOutflowsAgainstSettledHeadroom()
    {
        var result = Evaluate([Second, First, new("third", Today.AddDays(3), 200m)]);
        Assert.Equal("SYNTHETIC_WITHDRAWAL_SCENARIO_ONLY", result.Status);
        Assert.Equal(500m, result.DeclaredHeadroom);
        Assert.Equal(500m, result.TotalHypotheticalAmount);
        Assert.Equal(0m, result.RemainingHypotheticalHeadroom);
        Assert.Equal(2, result.Days.Count);
        Assert.Equal(Today, result.Days[0].Date);
        Assert.Equal(100m, result.Days[0].HypotheticalAmount);
        Assert.Equal(100m, result.Days[0].CumulativeHypotheticalAmount);
        Assert.Equal(400m, result.Days[0].RemainingHypotheticalHeadroom);
        Assert.Equal(400m, result.Days[1].HypotheticalAmount);
        Assert.Equal(500m, result.Days[1].CumulativeHypotheticalAmount);
        Assert.Equal(0m, result.Days[1].RemainingHypotheticalHeadroom);
        AssertNoAuthority(result);
    }

    [Fact]
    public void RejectsCumulativeOversubscriptionWithNoPartialResults()
    {
        AssertBlocked(Evaluate([First, Second, new("third", End, 200.01m)]), "INSUFFICIENT_DECLARED_HEADROOM");
    }

    [Fact]
    public void RejectsStaleFutureMismatchedAndOvercommittedTreasury()
    {
        foreach (var account in new[] { Account with { ObservedUtc = AsOf.AddHours(-2) },
            Account with { ObservedUtc = AsOf.AddSeconds(1) }, Account with { StatementSettledCash = 999m } })
            AssertBlocked(Plan.Evaluate(Request, account, [Reserve, Commitment], [First], AsOf, Age),
                "TREASURY_RECONCILIATION_REQUIRED");
        AssertBlocked(Plan.Evaluate(Request, Account, [Reserve with { Amount = 900m }, Commitment],
            [First], AsOf, Age), "TREASURY_RECONCILIATION_REQUIRED");
    }

    [Fact]
    public void RejectsCrossAccountCurrencyAndOtherAccountCommitments()
    {
        Assert.Throws<ArgumentException>(() => Plan.Evaluate(Request with { BrokerId = "other-broker" },
            Account, [], [First], AsOf, Age));
        Assert.Throws<ArgumentException>(() => Plan.Evaluate(Request with { AccountId = "other-account" },
            Account, [], [First], AsOf, Age));
        Assert.Throws<ArgumentException>(() => Plan.Evaluate(Request with { Currency = "USD" },
            Account, [], [First], AsOf, Age));
        AssertBlocked(Plan.Evaluate(Request, Account, [Reserve with { AccountId = "other-account" }],
            [First], AsOf, Age), "TREASURY_RECONCILIATION_REQUIRED");
    }

    [Fact]
    public void RejectsDuplicateAssumptionsEvenIdenticalOrAliased()
    {
        Assert.Throws<ArgumentException>(() => Evaluate([First, First]));
        Assert.Throws<ArgumentException>(() => Evaluate([First, First with { Amount = 101m }]));
        Assert.Throws<ArgumentException>(() => Evaluate([First, First with { Id = "Synthetic-First" }]));
    }

    [Fact]
    public void RequiresExplicitSyntheticModeBoundedDatesPositiveAmountAndCount()
    {
        Assert.Throws<ArgumentException>(() => Plan.Evaluate(Request with { SyntheticMode = false },
            Account, [], [First], AsOf, Age));
        Assert.Throws<ArgumentException>(() => Plan.Evaluate(Request with { HorizonEndUtcDate = Today.AddDays(-1) },
            Account, [], [First], AsOf, Age));
        Assert.Throws<ArgumentException>(() => Plan.Evaluate(Request with { HorizonEndUtcDate = Today.AddDays(366) },
            Account, [], [First], AsOf, Age));
        Assert.Throws<ArgumentException>(() => Evaluate([]));
        Assert.Throws<ArgumentException>(() => Evaluate([First with { Date = Today.AddDays(-1) }]));
        Assert.Throws<ArgumentException>(() => Evaluate([First with { Date = End.AddDays(1) }]));
        Assert.Throws<ArgumentException>(() => Evaluate([First with { Amount = 0m }]));
        Assert.Throws<ArgumentException>(() => Evaluate([First with { Amount = -1m }]));
        Assert.Throws<ArgumentException>(() => Evaluate([First with { Amount = 1000000000001m }]));
        Assert.Throws<ArgumentException>(() => Evaluate(Enumerable.Range(1, 367)
            .Select(i => new Plan.Assumption($"case-{i}", Today, 1m)).ToArray()));
    }

    [Fact]
    public void DigestIsCanonicalAndBindsScenarioTreasuryAndHorizon()
    {
        var original = Evaluate([First, Second]);
        Assert.Equal(64, original.EvidenceSha256.Length);
        Assert.Equal(original.EvidenceSha256, Evaluate([Second, First with { Amount = 100.00m }]).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Evaluate([First with { Amount = 101m }, Second]).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Evaluate([First, Second with { Date = End }]).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Plan.Evaluate(Request with { HorizonEndUtcDate = End.AddDays(1) },
            Account, [Reserve, Commitment], [First, Second], AsOf, Age).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Plan.Evaluate(Request, Account,
            [Reserve with { Amount = 301m }, Commitment], [First, Second], AsOf, Age).EvidenceSha256);
    }

    [Fact]
    public void ResultDoesNotExposeAccountPortfolioOrAssumptionIdentifiers()
    {
        foreach (var result in new[] { Evaluate([First, Second]),
            Evaluate([First, Second with { Amount = 500m }]) })
        {
            var json = JsonSerializer.Serialize(result);
            foreach (var identifier in new[] { Account.BrokerId, Account.AccountId, Reserve.Id,
                Reserve.PortfolioId, Commitment.Id, First.Id, Second.Id })
                Assert.DoesNotContain(identifier, json, StringComparison.Ordinal);
            AssertNoAuthority(result);
        }
    }
}
