using RAC.Application;

namespace RAC.Tests;

public sealed class RacCorporateActionProjectionTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff = Start.AddDays(10);
    private static readonly RacInstrumentIdentity Equity = new("B3", "FIXT3", RacAssetClass.Equity, "BRL", null);
    private static readonly RacInstrumentIdentity Fund = new("B3", "FIXT11", RacAssetClass.RealEstateFund, "BRL", null);
    private static readonly Guid Portfolio = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid Account = Guid.Parse("20000000-0000-4000-8000-000000000001");
    private const string Sha = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    // Lookup permits test-only RED to compile while the new contract is absent.
    private static Type Contract()
    {
        var type = typeof(RacInstrumentCatalog).Assembly.GetType("RAC.Application.RacCorporateActionProjection");
        Assert.True(type is not null, "Missing isolated corporate action projection contract");
        return type!;
    }
    private static object Position(long quantity = 100, decimal cost = 1300.25m,
        RacInstrumentIdentity? identity = null, Guid? portfolio = null, Guid? account = null,
        string environment = "PAPER", DateTimeOffset? asOf = null) =>
        Activator.CreateInstance(Contract().GetNestedType("Position")!, portfolio ?? Portfolio, account ?? Account,
            environment, identity ?? Equity, quantity, cost, asOf ?? Start)!;
    private static object Action(string id = "fixture_split", long numerator = 2, long denominator = 1,
        RacInstrumentIdentity? identity = null, string? kind = null, DateTimeOffset? effective = null,
        DateTimeOffset? observed = null, DateTimeOffset? available = null, string? sha = null) =>
        Activator.CreateInstance(Contract().GetNestedType("ActionReceipt")!, id, identity ?? Equity,
            kind ?? (numerator > denominator ? "SPLIT" : "GROUPING"), numerator, denominator,
            effective ?? Start.AddDays(3), observed ?? Start.AddDays(1),
            available ?? Start.AddDays(2), "fixture_source", sha ?? Sha)!;
    private static dynamic Project(object position, object[] events, DateTimeOffset? cutoff = null)
    {
        var array = Array.CreateInstance(Contract().GetNestedType("ActionReceipt")!, events.Length);
        for (var i = 0; i < events.Length; i++) array.SetValue(events[i], i);
        return Contract().GetMethod("Build")!.Invoke(null, [position, array, cutoff ?? Cutoff])!;
    }
    private static void Valid(dynamic result, long quantity, decimal basis, int count)
    {
        Assert.Equal(quantity, (long?)result.ProjectedQuantity);
        Assert.Equal(basis, (decimal?)result.TotalCostBasis);
        Assert.Equal(basis, (decimal?)result.AverageCostNumerator);
        Assert.Equal(quantity, (long?)result.AverageCostDenominator);
        Assert.Equal(count, (int)result.AppliedEvents.Count);
        Assert.False((bool)result.EntitlementVerified);
        Assert.False((bool)result.SourceVerified);
        Assert.False((bool)result.TaxTreatmentVerified);
        Assert.False((bool)result.TradingAuthorized);
    }
    private static void Blocked(dynamic result, string reason)
    {
        Assert.Null((long?)result.ProjectedQuantity);
        Assert.Null((decimal?)result.TotalCostBasis);
        Assert.Null((decimal?)result.AverageCostNumerator);
        Assert.Null((long?)result.AverageCostDenominator);
        Assert.Empty((System.Collections.IEnumerable)result.AppliedEvents);
        Assert.Equal(reason, (string)result.Reason);
        Assert.False((bool)result.TradingAuthorized);
    }

    [Fact]
    public void SplitPreservesExactTotalBasisAndRationalAverageWithoutRounding()
    {
        dynamic result = Project(Position(), [Action()]);
        Valid(result, 200, 1300.25m, 1);
        Assert.Equal(Portfolio, (Guid)result.PortfolioId);
        Assert.Equal(Account, (Guid)result.AccountId);
        Assert.Equal("PAPER", (string)result.Environment);
        Assert.Equal("fixture_split", (string)result.AppliedEvents[0].EventId);
        Assert.Equal(100L, (long)result.AppliedEvents[0].QuantityBefore);
        Assert.Equal(200L, (long)result.AppliedEvents[0].QuantityAfter);
    }

    [Fact]
    public void GroupingWithExactWholeUnitsPreservesCost()
    {
        Valid(Project(Position(quantity: 30, cost: 100m, identity: Fund),
            [Action(identity: Fund, numerator: 1, denominator: 10)]), 3, 100m, 1);
    }

    [Fact]
    public void FractionalGroupingNeverRoundsOrInventsCashInLieu()
    {
        Blocked(Project(Position(quantity: 101), [Action(numerator: 1, denominator: 10)]),
            "FRACTIONAL_RECONCILIATION_REQUIRED");
    }

    [Fact]
    public void MultipleActionsReplayChronologicallyAndDeduplicateExactEvents()
    {
        var first = Action(id: "first", numerator: 3);
        var second = Action(id: "second", numerator: 1, denominator: 2, effective: Start.AddDays(4));
        dynamic ordered = Project(Position(), [first, second]);
        dynamic shuffled = Project(Position(), [second, first, first]);
        Valid(ordered, 150, 1300.25m, 2);
        Valid(shuffled, 150, 1300.25m, 2);
        Assert.Equal((string)ordered.EvidenceSha256, (string)shuffled.EvidenceSha256);
        Assert.Equal("first", (string)shuffled.AppliedEvents[0].EventId);
    }

    [Fact]
    public void ConflictCannotSelectOneRatioAndSameEffectiveTimeIsAmbiguous()
    {
        Blocked(Project(Position(), [Action(), Action(numerator: 3)]), "CONFLICTING_EVENT");
        Blocked(Project(Position(), [Action(), Action(id: "another", numerator: 3)]),
            "AMBIGUOUS_EFFECTIVE_TIME");
    }

    [Fact]
    public void AFailureAfterAValidSplitNeverPublishesPartialProjection()
    {
        Blocked(Project(Position(quantity: 101), [Action(), Action(id: "second",
            numerator: 1, denominator: 10, effective: Start.AddDays(4))]),
            "FRACTIONAL_RECONCILIATION_REQUIRED");
    }

    [Fact]
    public void UnavailableFuturePayloadCannotContaminatePastOrDigest()
    {
        var first = Action();
        var invalidFuture = Action(id: "future", numerator: -1, sha: "bad", available: Cutoff.AddSeconds(1));
        dynamic original = Project(Position(), [first]);
        dynamic historical = Project(Position(), [invalidFuture, first]);
        Valid(historical, 200, 1300.25m, 1);
        Assert.Equal((string)original.EvidenceSha256, (string)historical.EvidenceSha256);
    }

    [Fact]
    public void KnownFutureEffectiveActionDoesNotAdjustPositionYet()
    {
        Valid(Project(Position(), [Action(effective: Cutoff.AddSeconds(1))]), 100, 1300.25m, 0);
    }

    [Fact]
    public void SuppliedActionAtOrBeforeBaselineRequiresIndependentReconciliation()
    {
        Blocked(Project(Position(), [Action(effective: Start)]), "BASELINE_RECONCILIATION_REQUIRED");
    }

    [Fact]
    public void NoCrossInstrumentOrClassFallbackAndNoRealEnvironment()
    {
        Blocked(Project(Position(), [Action(identity: Equity with { AssetClass = RacAssetClass.RealEstateFund })]),
            "SCOPE_MISMATCH");
        Blocked(Project(Position(environment: "REAL"), [Action()]), "INVALID_POSITION");
        Blocked(Project(Position(portfolio: Guid.Empty), [Action()]), "INVALID_POSITION");
        Blocked(Project(Position(account: Guid.Empty), [Action()]), "INVALID_POSITION");
    }

    [Fact]
    public void InvalidRatioChronologyHashAndOverflowFailClosed()
    {
        foreach (var action in new[] { Action(numerator: 0), Action(numerator: 1, denominator: 1),
            Action(kind: "GROUPING"), Action(observed: Start.AddDays(4)), Action(sha: "bad") })
            Blocked(Project(Position(), [action]), "INVALID_EVENT");
        Blocked(Project(Position(quantity: long.MaxValue), [Action()]), "QUANTITY_OVERFLOW");
    }

    [Fact]
    public void EvidenceBindsExactAccountPortfolioAndPositionWithoutRealData()
    {
        dynamic original = Project(Position(), [Action()]);
        dynamic other = Project(Position(account: Guid.NewGuid()), [Action()]);
        Assert.NotEqual((string)original.EvidenceSha256, (string)other.EvidenceSha256);
        dynamic another = Project(Position(portfolio: Guid.NewGuid()), [Action()]);
        Assert.NotEqual((string)original.EvidenceSha256, (string)another.EvidenceSha256);
        dynamic changed = Project(Position(cost: 1300.26m), [Action()]);
        Assert.NotEqual((string)original.EvidenceSha256, (string)changed.EvidenceSha256);
    }
}
