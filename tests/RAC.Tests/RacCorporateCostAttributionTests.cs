using RAC.Application;
using static RAC.Application.RacCorporateCostAttribution;

namespace RAC.Tests;

public sealed class RacCorporateCostAttributionTests
{
    private static readonly Period Month = new(new(2026, 11, 1), new(2026, 11, 30));
    private static readonly DateOnly AsOf = new(2026, 12, 1);
    private static readonly Recipient Ana = new("ana", "qwen:3b");
    private static readonly Recipient Carlos = new("carlos", "qwen:3b");
    private static readonly Recipient Rafael = new("rafael", "gemma:2b");
    private static readonly Recipient[] Roster = [Ana, Carlos, Rafael];

    private static CostEvidence Cost(string id, long cents, bool estimated, params Share[] shares) =>
        new(id, "source-" + id, Month, "BRL", CostCategory.Infrastructure, cents, estimated, shares);

    [Fact]
    public void SharedCentsAreConservedAndAuditableWithoutFinancialAuthority()
    {
        CostEvidence[] costs =
        [
            Cost("shared", 101, false, new Share(Rafael, 1), new Share(Carlos, 1), new Share(Ana, 1)),
            Cost("direct", 20, false, new Share(Ana, 1)),
            Cost("estimate", 15, true, new Share(Carlos, 1))
        ];
        DeliveryEvidence[] deliveries =
        [
            new("ana-review", Month, Ana, 4, 2, 100, null),
            new("carlos-review", Month, Carlos, 3, 3, null, 200),
            new("rafael-review", Month, Rafael, 0, 0, null, null)
        ];
        var report = Evaluate(Month, AsOf, Roster, costs, deliveries);

        Assert.Equal(121, report.TotalKnownActualCostCents);
        Assert.Equal(15, report.TotalEstimatedCostCents);
        Assert.Equal(121, report.Rows.Sum(x => x.KnownActualCostCents));
        Assert.True(report.EveryRecipientHasActualCostEvidence);
        Assert.False(report.EveryRecipientHasObservedBenefitEvidence);
        Assert.Null(report.TotalObservedBenefitCents);
        Assert.Null(report.ObservedBenefitMinusKnownCostCents);
        Assert.False(report.ExecutionAuthorized);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.PromotionAuthorized);
        Assert.False(report.BudgetChangeAuthorized);

        var ana = Assert.Single(report.Rows, x => x.Recipient == Ana);
        Assert.Equal(54, ana.KnownActualCostCents);
        Assert.Equal(100, ana.ObservedBenefitCents);
        Assert.Equal(46, ana.ObservedBenefitMinusKnownCostCents);
        Assert.Equal(27m, ana.KnownCostPerAcceptedDeliveryCents);
        Assert.Equal(50m, ana.AcceptancePercent);
        Assert.Equal(new[] { "ana-review", "direct", "shared" }, ana.EvidenceIds);
        var carlos = Assert.Single(report.Rows, x => x.Recipient == Carlos);
        Assert.Equal(34, carlos.KnownActualCostCents);
        Assert.Equal(15, carlos.EstimatedCostCents);
        Assert.Equal(200, carlos.EstimatedBenefitCents);
        Assert.Null(carlos.ObservedBenefitCents);
        Assert.Null(carlos.ObservedBenefitMinusKnownCostCents);
        Assert.Null(carlos.KnownCostPerAcceptedDeliveryCents);
        var rafael = Assert.Single(report.Rows, x => x.Recipient == Rafael);
        Assert.Equal(33, rafael.KnownActualCostCents);
        Assert.Null(rafael.KnownCostPerAcceptedDeliveryCents);
        Assert.Null(rafael.AcceptancePercent);

        var reordered = Evaluate(Month, AsOf, Roster.Reverse().ToArray(),
            costs.Reverse().Select(x => x with { Shares = x.Shares.Reverse().ToArray() }).ToArray(),
            deliveries.Reverse().ToArray());
        Assert.Equal(report.Rows.Select(x => (x.Recipient, x.KnownActualCostCents)),
            reordered.Rows.Select(x => (x.Recipient, x.KnownActualCostCents)));
    }

    [Fact]
    public void UnknownCostAndUnknownBenefitDoNotBecomeZeroEvidence()
    {
        var report = Evaluate(Month, AsOf, Roster, [Cost("zero", 0, false, new Share(Ana, 1))],
            [new("observed-zero", Month, Ana, 1, 0, 0, null)]);
        var ana = Assert.Single(report.Rows, x => x.Recipient == Ana);
        var carlos = Assert.Single(report.Rows, x => x.Recipient == Carlos);
        Assert.True(ana.HasActualCostEvidence);
        Assert.Equal(0, ana.ObservedBenefitCents);
        Assert.Equal(0, ana.ObservedBenefitMinusKnownCostCents);
        Assert.False(carlos.HasActualCostEvidence);
        Assert.Null(carlos.ObservedBenefitCents);
        Assert.Null(carlos.ObservedBenefitMinusKnownCostCents);
        Assert.False(report.EveryRecipientHasActualCostEvidence);
        Assert.Null(report.TotalObservedBenefitCents);
    }

    [Fact]
    public void CompletelyObservedAdvisoryCanReconcileKnownCostAndBenefit()
    {
        var report = Evaluate(Month, AsOf, [Ana],
            [Cost("direct", 30, false, new Share(Ana, 1))],
            [new("review", Month, Ana, 1, 1, 100, 150)]);
        Assert.Equal(100, report.TotalObservedBenefitCents);
        Assert.Equal(70, report.ObservedBenefitMinusKnownCostCents);
        Assert.Equal(100m, Assert.Single(report.Rows).AcceptancePercent);
        Assert.False(report.PromotionAuthorized);
    }

    [Fact]
    public void CategoriesSeparateEnergyEstimateFromMeasuredInfrastructure()
    {
        var report = Evaluate(Month, AsOf, [Ana],
            [Cost("metered", 30, false, new Share(Ana, 1)) with { Category = CostCategory.Energy },
             Cost("hardware", 20, false, new Share(Ana, 1)) with { Category = CostCategory.Hardware },
             Cost("estimated-electricity", 10, true, new Share(Ana, 1)) with { Category = CostCategory.Energy }],
            [new("review", Month, Ana, 1, 1, 100, null)]);
        Assert.Equal(50, report.TotalKnownActualCostCents);
        Assert.Equal(10, report.TotalEstimatedCostCents);
        Assert.Equal(30, report.KnownActualCostsByCategory[CostCategory.Energy]);
        Assert.Equal(20, report.KnownActualCostsByCategory[CostCategory.Hardware]);
        Assert.Equal(10, report.EstimatedCostsByCategory[CostCategory.Energy]);
        Assert.Null(report.ObservedBenefitMinusKnownCostCents);
        Assert.Null(Assert.Single(report.Rows).ObservedBenefitMinusKnownCostCents);
    }
    [Fact]
    public void DuplicateEvidenceOrSourceCannotDoubleCountCost()
    {
        var prior = Cost("one", 10, false, new Share(Ana, 1));
        Assert.Throws<ArgumentException>(() => Evaluate(Month, AsOf, Roster, [prior, prior], []));
        Assert.Throws<ArgumentException>(() => Evaluate(Month, AsOf, Roster,
            [prior, prior with { EvidenceId = "two" }], []));
        Assert.Throws<ArgumentException>(() => Evaluate(Month, AsOf, Roster, [prior],
            [new("one", Month, Ana, 1, 1, 0, null)]));
    }

    [Fact]
    public void RejectsInvalidScopeMoneyPeriodAndAllocation()
    {
        var valid = Cost("one", 10, false, new Share(Ana, 1));
        CostEvidence[] rejected =
        [
            valid with { Currency = "USD" },
            valid with { AmountCents = -1 },
            valid with { Period = new(new(2026, 12, 1), new(2026, 12, 31)) },
            valid with { Shares = [] },
            valid with { Shares = [new Share(Ana, 0)] },
            valid with { Shares = [new Share(Ana, 1), new Share(Ana, 2)] },
            valid with { Shares = [new(new("unknown", "model:1"), 1)] },
            valid with { Category = (CostCategory)999 },
            valid with { EvidenceId = " invalid " },
            valid with { SourceKey = " " }
        ];
        foreach(var cost in rejected)
            Assert.Throws<ArgumentException>(() => Evaluate(Month, AsOf, Roster, [cost], []));
        Assert.Throws<ArgumentException>(() => Evaluate(Month, new(2026, 11, 1), Roster, [], []));
        Assert.Throws<ArgumentException>(() => Evaluate(Month, AsOf, [Ana, Ana], [], []));
    }

    [Fact]
    public void InvalidDeliveryEvidenceCannotImplyProductivity()
    {
        DeliveryEvidence valid = new("a-review", Month, Ana, 1, 1, 0, null);
        DeliveryEvidence[] invalid =
        [
            valid with { ReviewedDeliveries = 0 },
            valid with { AcceptedDeliveries = -1 },
            valid with { ObservedBenefitCents = -1 },
            valid with { Recipient = new("unknown", "model:1") },
            valid with { Period = new(new(2026, 10, 1), new(2026, 10, 31)) },
        ];
        foreach(var entry in invalid)
            Assert.Throws<ArgumentException>(() => Evaluate(Month, AsOf, Roster, [], [entry]));
        Assert.Throws<ArgumentException>(() => Evaluate(Month, AsOf, Roster, [],
            [valid, valid with { EvidenceId = "second-review" }]));
    }

    [Fact]
    public void SameAgentUsingTwoModelsRemainsTwoDistinctCostRecipients()
    {
        Recipient other = new("ana", "gemma:2b");
        var report = Evaluate(Month, AsOf, [Ana, other],
            [Cost("model-a", 10, false, new Share(Ana, 1)),
             Cost("model-b", 20, false, new Share(other, 1))],
            []);
        Assert.Equal(2, report.Rows.Count);
        Assert.Equal(10, Assert.Single(report.Rows, x => x.Recipient == Ana).KnownActualCostCents);
        Assert.Equal(20, Assert.Single(report.Rows, x => x.Recipient == other).KnownActualCostCents);
        Assert.False(report.EveryRecipientHasObservedBenefitEvidence);
    }
    [Fact]
    public void MaximumBoundedMoneyAndWeightsDoNotOverflowOrLoseCents()
    {
        const long cents = 1_000_000_000_000;
        var report = Evaluate(Month, AsOf, [Ana, Carlos],
            [Cost("max", cents, false, new Share(Ana, 1_000_000_000), new Share(Carlos, 999_999_999))], []);
        Assert.Equal(cents, report.TotalKnownActualCostCents);
        Assert.Equal(cents, report.Rows.Sum(x => x.KnownActualCostCents));
        Assert.Equal(500_000_000_250, Assert.Single(report.Rows, x => x.Recipient == Ana).KnownActualCostCents);
        Assert.Equal(499_999_999_750, Assert.Single(report.Rows, x => x.Recipient == Carlos).KnownActualCostCents);
    }
    [Fact]
    public void WeightedAllocationUsesIntegerRemaindersAndKeepsAllCents()
    {
        var report = Evaluate(Month, AsOf, Roster,
            [Cost("weighted", 1, false, new Share(Ana, 1), new Share(Carlos, 2), new Share(Rafael, 3))], []);
        Assert.Equal(0, Assert.Single(report.Rows, x => x.Recipient == Ana).KnownActualCostCents);
        Assert.Equal(0, Assert.Single(report.Rows, x => x.Recipient == Carlos).KnownActualCostCents);
        Assert.Equal(1, Assert.Single(report.Rows, x => x.Recipient == Rafael).KnownActualCostCents);
        Assert.Equal(1, report.Rows.Sum(x => x.KnownActualCostCents));
    }
}
