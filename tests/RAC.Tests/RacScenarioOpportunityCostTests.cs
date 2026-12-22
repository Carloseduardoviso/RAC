using RAC.Application;
using static RAC.Application.RacScenarioOpportunityCost;

namespace RAC.Tests;

public sealed class RacScenarioOpportunityCostTests
{
    private static readonly DateTimeOffset AsOf = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly RacTreasuryAccount Cash = new("synthetic-broker", "synthetic-account", "BRL", 1000m, 1000m, AsOf);
    private static readonly RacTreasuryCommitment[] Commitments =
    [
        new("synthetic-reserve", Cash.BrokerId, Cash.AccountId, "BRL", "simulation", 200m, "RESERVE"),
        new("synthetic-commitment", Cash.BrokerId, Cash.AccountId, "BRL", "simulation", 100m, "COMMITMENT")
    ];
    private static readonly Request Base = new("comparison", "BRL", 500m, 90);
    private static readonly Assumption Benchmark = new("cash", true, "BRL", .01m, 0m, 0m, 1m, 1m);
    private static readonly Assumption Alternative = new("model", false, "BRL", .10m, 5m, 3m, 2m, 6m);
    private static readonly Assumption Stress = new("stress", false, "BRL", -.20m, 5m, 3m, 2m, 0m);
    private static Result Evaluate(Request? request = null, RacTreasuryAccount? account = null,
        IReadOnlyList<Assumption>? assumptions = null) => Compare(request ?? Base, account ?? Cash,
            Commitments, assumptions ?? [Benchmark, Alternative, Stress], AsOf, TimeSpan.FromHours(1));

    [Fact]
    public void ComputesCommonHorizonNetAmountsAndDifferenceFromCashWithoutRecommendations()
    {
        var result = Evaluate();
        Assert.Equal("SYNTHETIC_COMPARISON_ONLY", result.Status);
        Assert.Equal(90, result.HorizonDays);
        Assert.Equal(503m, result.BenchmarkClosing);
        var model = Assert.Single(result.Scenarios, x => x.Id == "model");
        // 500 - 5 entry = 495, gross 544.50, less 3 exit, 2 holding, 6 hypothetical tax.
        Assert.Equal(533.5m, model.NetClosing);
        Assert.Equal(33.5m, model.NetChange);
        Assert.Equal(30.5m, model.DifferenceFromCash);
        var stress = Assert.Single(result.Scenarios, x => x.Id == "stress");
        Assert.Equal(391m, stress.NetClosing);
        Assert.Equal(-109m, stress.NetChange);
        Assert.Equal(-112m, stress.DifferenceFromCash);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.TransferAuthorized);
        Assert.False(result.RiskChangeAuthorized);
        Assert.False(result.RecommendationProvided);
        Assert.False(result.TaxDetermined);
        Assert.False(result.ReturnGuaranteed);
    }

    [Fact]
    public void TreasuryReconciliationAndAvailableCashAreMandatory()
    {
        var mismatch = Evaluate(account: Cash with { StatementSettledCash = 900m });
        Assert.Equal("TREASURY_RECONCILIATION_REQUIRED", mismatch.Status);
        Assert.Empty(mismatch.Scenarios);
        Assert.Null(mismatch.BenchmarkClosing);
        Assert.Equal("TREASURY_RECONCILIATION_REQUIRED",
            Evaluate(account: Cash with { ObservedUtc = AsOf.AddHours(-2) }).Status);
        Assert.Equal("INSUFFICIENT_DECLARED_HEADROOM", Evaluate(request: Base with { Principal = 701m }).Status);
        Assert.Equal("SYNTHETIC_COMPARISON_ONLY", Evaluate(request: Base with { Principal = 700m }).Status);
    }

    [Fact]
    public void RejectsMissingOrMixedAssumptionsAndImpossibleNoLeverageScenario()
    {
        Assert.Throws<ArgumentException>(() => Evaluate(assumptions: [Benchmark, Alternative with { AssumedTax = null }, Stress]));
        Assert.Throws<ArgumentException>(() => Evaluate(assumptions: [Benchmark, Alternative with { Currency = "USD" }, Stress]));
        Assert.Throws<ArgumentException>(() => Evaluate(assumptions: [Benchmark, Alternative with { Id = "cash" }, Stress]));
        Assert.Throws<ArgumentException>(() => Evaluate(assumptions: [Benchmark, Alternative with { IsCash = true }, Stress]));
        Assert.Throws<ArgumentException>(() => Evaluate(assumptions: [Benchmark, Alternative with { EntryCost = -1m }, Stress]));
        Assert.Throws<ArgumentException>(() => Evaluate(assumptions: [Benchmark, Alternative with { HorizonGrossReturn = -1.01m }, Stress]));
        Assert.Throws<ArgumentException>(() => Evaluate(assumptions: [Benchmark, Alternative, Stress with { HorizonGrossReturn = .01m }]));
        Assert.Throws<ArgumentException>(() => Evaluate(request: Base with { HorizonDays = 0 }));
        var impossible = Evaluate(assumptions: [Benchmark, Alternative, Stress with { ExitCost = 500m }]);
        Assert.Equal("INFEASIBLE_WITHOUT_EXTERNAL_FUNDS", impossible.Status);
        Assert.Empty(impossible.Scenarios);
        Assert.Null(impossible.BenchmarkClosing);
    }

    [Fact]
    public void DigestBindsEvidenceAndInputsButIsIndependentOfDeclaredScenarioOrder()
    {
        var first = Evaluate();
        var reordered = Evaluate(assumptions: [Stress, Benchmark, Alternative]);
        Assert.Equal(first.EvidenceSha256, reordered.EvidenceSha256);
        Assert.Equal(first.Scenarios.ToArray(), reordered.Scenarios.ToArray());
        Assert.NotEqual(first.EvidenceSha256, Evaluate(assumptions: [Benchmark, Alternative with { AssumedTax = 7m }, Stress]).EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256, Evaluate(request: Base with { HorizonDays = 91 }).EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256, Evaluate(account: Cash with { ObservedUtc = AsOf.AddMinutes(-1) }).EvidenceSha256);
        Assert.Equal(64, first.EvidenceSha256!.Length);
    }
}
