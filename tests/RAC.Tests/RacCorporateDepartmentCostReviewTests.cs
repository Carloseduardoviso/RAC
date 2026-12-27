using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacCorporateCostAttribution;
using static RAC.Application.RacCorporateDepartmentCostReview;

namespace RAC.Tests;

public sealed class RacCorporateDepartmentCostReviewTests
{
    private static readonly Period Month=new(new(2026,11,1),new(2026,11,30));
    private static readonly DateOnly AsOf=new(2026,12,1);
    private static readonly Recipient A=new("synthetic-alpha","model-one");
    private static readonly Recipient B=new("synthetic-beta","model-two");
    private static readonly Recipient C=new("synthetic-gamma","model-two");
    private static readonly Assignment[] Roster=[new(A,"engineering","development"),new(B,"engineering","development"),new(C,"assurance","verification")];
    private static CostEvidence Cost(string id,long cents,bool estimated,params Share[] shares)=>
        new(id,"source-"+id,Month,"BRL",CostCategory.Infrastructure,cents,estimated,shares);
    private static CostEvidence[] Costs()=>
        [Cost("shared-cost",101,false,new Share(C,1),new Share(A,1),new Share(B,1)),Cost("direct-cost",20,false,new Share(A,1))];
    private static DeliveryEvidence[] Deliveries()=>
        [new("alpha-review",Month,A,4,2,100,null),new("beta-review",Month,B,6,6,200,null),
         new("gamma-review",Month,C,0,0,0,null)];
    private static Request Scope(IReadOnlyList<CostEvidence>? costs=null,IReadOnlyList<DeliveryEvidence>? deliveries=null)=>
        new("SYNTHETIC_PAPER",Month,AsOf,Roster,(costs??Costs()).Select(x=>x.EvidenceId).ToArray(),
            (deliveries??Deliveries()).Select(x=>x.EvidenceId).ToArray());

    private static void NoAuthority(RacCorporateDepartmentCostReview.Report report)
    {
        Assert.False(report.EvidencePopulationVerified);Assert.False(report.EvidenceContentVerified);
        Assert.False(report.RealCostVerified);Assert.False(report.ExecutionAuthorized);Assert.False(report.PromotionAuthorized);
        Assert.False(report.BudgetChangeAuthorized);Assert.False(report.TradingAuthorized);
    }
    private static void NoIdentities(RacCorporateDepartmentCostReview.Report report)
    {
        var json=JsonSerializer.Serialize(report);
        Assert.DoesNotContain("synthetic-alpha",json);Assert.DoesNotContain("synthetic-beta",json);
        Assert.DoesNotContain("synthetic-gamma",json);Assert.DoesNotContain("model-one",json);Assert.DoesNotContain("model-two",json);
        Assert.DoesNotContain("alpha-review",json);Assert.DoesNotContain("shared-cost",json);Assert.DoesNotContain("PRIVATE_",json);
    }
    private static void Refused(RacCorporateDepartmentCostReview.Report report,string finding)
    {
        Assert.Equal("DECLARED_POPULATION_MISMATCH",report.Status);
        Assert.Contains(finding,report.Findings);Assert.Empty(report.Functions);Assert.Empty(report.Departments);
        Assert.Null(report.Total);Assert.Null(report.EvidenceSha256);
        NoAuthority(report);NoIdentities(report);
    }

    [Fact]
    public void Reuses_exact_shared_cent_attribution_and_weights_quality_by_delivery_count_not_average_of_percentages()
    {
        var report=RacCorporateDepartmentCostReview.Evaluate(Scope(),Costs(),Deliveries());
        Assert.Equal("DECLARED_COVERAGE_ONLY",report.Status);Assert.Empty(report.Findings);
        Assert.Equal(2,report.Departments.Count);Assert.Equal(2,report.Functions.Count);
        var development=Assert.Single(report.Functions,x=>x.DepartmentId=="engineering"&&x.FunctionId=="development").Metrics;
        Assert.Equal(2,development.RecipientCount);Assert.Equal(88,development.KnownActualCostCents);
        Assert.Equal(10,development.ReviewedDeliveries);Assert.Equal(8,development.AcceptedDeliveries);
        Assert.Equal(80m,development.AcceptancePercent);Assert.Equal(11m,development.CostPerAcceptedDeliveryCents);
        Assert.Equal(300,development.ObservedBenefitCents);Assert.Equal(212,development.ObservedBenefitMinusKnownCostCents);
        var assurance=Assert.Single(report.Departments,x=>x.DepartmentId=="assurance").Metrics;
        Assert.Equal(33,assurance.KnownActualCostCents);Assert.Equal(0,assurance.ReviewedDeliveries);
        Assert.Null(assurance.AcceptancePercent);Assert.Null(assurance.CostPerAcceptedDeliveryCents);
        Assert.Equal(0,assurance.ObservedBenefitCents);
        var total=Assert.IsType<Metrics>(report.Total);
        Assert.Equal(121,total.KnownActualCostCents);Assert.Equal(3,total.RecipientCount);
        Assert.Equal(80m,total.AcceptancePercent);Assert.Equal(15.125m,total.CostPerAcceptedDeliveryCents);
        Assert.Equal(179,total.ObservedBenefitMinusKnownCostCents);Assert.Equal(3,total.DeliveredEvidenceRecipients);
        Assert.Equal(total.KnownActualCostCents,report.Departments.Sum(x=>x.Metrics.KnownActualCostCents));
        Assert.Equal(total.KnownActualCostCents,report.Functions.Sum(x=>x.Metrics.KnownActualCostCents));
        Assert.Matches("^[A-F0-9]{64}$",report.EvidenceSha256!);
        NoAuthority(report);NoIdentities(report);
    }

    [Fact]
    public void Department_rollup_aggregates_multiple_functions_same_department_without_double_counting()
    {
        var roster=Roster.Select(x=>x.Recipient==B?x with{FunctionId="operations"}:x).ToArray();
        var report=RacCorporateDepartmentCostReview.Evaluate(Scope() with{Assignments=roster},Costs(),Deliveries());
        Assert.Equal(3,report.Functions.Count);
        var eng=Assert.Single(report.Departments,x=>x.DepartmentId=="engineering").Metrics;
        Assert.Equal(88,eng.KnownActualCostCents);Assert.Equal(80m,eng.AcceptancePercent);
        Assert.Equal(10,eng.ReviewedDeliveries);Assert.Equal(8,eng.AcceptedDeliveries);
    }

    [Fact]
    public void Partial_declared_population_distinguishes_estimate_missing_and_known_zero_without_reporting_incomplete_quality_or_cost_ratios()
    {
        var costs=new[]{Cost("shared-cost",100,false,new Share(A,1),new Share(B,1)),
            Cost("direct-cost",20,false,new Share(A,1)),Cost("estimated-cost",15,true,new Share(B,1))};
        var deliveries=Deliveries().Take(2).ToArray();
        var r=RacCorporateDepartmentCostReview.Evaluate(Scope(costs,deliveries),costs,deliveries);
        Assert.Equal("DECLARED_PARTIAL_COVERAGE",r.Status);
        var assurance=Assert.Single(r.Departments,x=>x.DepartmentId=="assurance").Metrics;
        Assert.Equal(0,assurance.ActualCostEvidenceRecipients);Assert.Equal(0,assurance.KnownActualCostCents);
        Assert.Equal(0,assurance.DeliveredEvidenceRecipients);Assert.Null(assurance.ReviewedDeliveries);
        Assert.Null(assurance.AcceptancePercent);Assert.Null(assurance.ObservedBenefitCents);
        var total=Assert.IsType<Metrics>(r.Total);
        Assert.Equal(120,total.KnownActualCostCents);Assert.Equal(15,total.EstimatedCostCents);
        Assert.Equal(2,total.ActualCostEvidenceRecipients);Assert.Equal(1,total.EstimatedCostEvidenceRecipients);
        Assert.Null(total.AcceptedDeliveries);Assert.Null(total.ReviewedDeliveries);Assert.Null(total.AcceptancePercent);
        Assert.Null(total.CostPerAcceptedDeliveryCents);Assert.Null(total.ObservedBenefitMinusKnownCostCents);
        var eng=Assert.Single(r.Departments,x=>x.DepartmentId=="engineering").Metrics;
        Assert.Equal(80m,eng.AcceptancePercent);Assert.Null(eng.CostPerAcceptedDeliveryCents);
        Assert.Null(eng.ObservedBenefitMinusKnownCostCents);
        NoAuthority(r);NoIdentities(r);
    }

    [Fact]
    public void Exact_declared_zero_cost_and_zero_reviews_keep_explicit_zero_denominators_distinct_from_missing_evidence()
    {
        var costs=new[]{Cost("zero-a",0,false,new Share(A,1)),Cost("zero-b",0,false,new Share(B,1)),
            Cost("zero-c",0,false,new Share(C,1))};
        var deliveries=Deliveries().Select(d=>d with {ReviewedDeliveries=0,AcceptedDeliveries=0,ObservedBenefitCents=0}).ToArray();
        var r=RacCorporateDepartmentCostReview.Evaluate(Scope(costs,deliveries),costs,deliveries);
        Assert.Equal("DECLARED_COVERAGE_ONLY",r.Status);var total=r.Total!;
        Assert.Equal(3,total.ActualCostEvidenceRecipients);Assert.Equal(0,total.KnownActualCostCents);
        Assert.Equal(0,total.ReviewedDeliveries);Assert.Equal(0,total.AcceptedDeliveries);
        Assert.Null(total.AcceptancePercent);Assert.Null(total.CostPerAcceptedDeliveryCents);
        Assert.Equal(0,total.ObservedBenefitMinusKnownCostCents);
    }

    [Fact]
    public void Declared_population_omissions_extras_and_case_aliases_are_refused_without_partial_values()
    {
        var costs=Costs();var deliveries=Deliveries();var req=Scope();
        Refused(RacCorporateDepartmentCostReview.Evaluate(req,[costs[0]],deliveries),"COST_POPULATION_MISMATCH");
        Refused(RacCorporateDepartmentCostReview.Evaluate(req,[..costs,Cost("extra-cost",1,false,new Share(A,1))],deliveries),"COST_POPULATION_MISMATCH");
        Refused(RacCorporateDepartmentCostReview.Evaluate(req,[costs[0],costs[1] with{EvidenceId="DIRECT-COST"}],deliveries),"COST_POPULATION_MISMATCH");
        Refused(RacCorporateDepartmentCostReview.Evaluate(req,costs,deliveries.Take(2).ToArray()),"DELIVERY_POPULATION_MISMATCH");
        Refused(RacCorporateDepartmentCostReview.Evaluate(req,costs,[..deliveries,deliveries[0]]),"DELIVERY_POPULATION_MISMATCH");
    }

    [Fact]
    public void Canonical_replay_is_invariant_to_roster_cost_population_share_order_and_binds_legal_metadata_change()
    {
        var scope=Scope();var costs=Costs();var deliveries=Deliveries();
        var baseline=RacCorporateDepartmentCostReview.Evaluate(scope,costs,deliveries);
        var replay=RacCorporateDepartmentCostReview.Evaluate(scope with{
            Assignments=scope.Assignments.Reverse().ToArray(),ExpectedCostEvidenceIds=scope.ExpectedCostEvidenceIds.Reverse().ToArray(),
            ExpectedDeliveryEvidenceIds=scope.ExpectedDeliveryEvidenceIds.Reverse().ToArray()},
            costs.Reverse().Select(c=>c with{Shares=c.Shares.Reverse().ToArray()}).ToArray(),deliveries.Reverse().ToArray());
        Assert.Equal(JsonSerializer.Serialize(baseline),JsonSerializer.Serialize(replay));
        var changed=RacCorporateDepartmentCostReview.Evaluate(scope,costs.Select(c=>c.EvidenceId=="direct-cost"?
            c with{AmountCents=21}:c).ToArray(),deliveries);
        Assert.NotEqual(baseline.EvidenceSha256,changed.EvidenceSha256);
    }

    [Fact]
    public void Invalid_scope_assignment_aliases_foreign_recipients_duplicate_sources_and_self_populations_fail_without_private_details()
    {
        var scope=Scope();var costs=Costs();var delivery=Deliveries();
        foreach(var request in new[]{scope with{Mode="LIVE"},scope with{AsOf=Month.Start},
            scope with{Assignments=[Roster[0],Roster[0]]},scope with{Assignments=[Roster[0] with{DepartmentId="PRIVATE_SCOPE"}]},
            scope with{ExpectedCostEvidenceIds=["shared-cost","SHARED-COST"]},
            scope with{ExpectedDeliveryEvidenceIds=["alpha-review","alpha-review"]},
            scope with{ExpectedCostEvidenceIds=["alpha-review"],ExpectedDeliveryEvidenceIds=["alpha-review"]}})
            Assert.DoesNotContain("PRIVATE_",Assert.Throws<ArgumentException>(()=>
                RacCorporateDepartmentCostReview.Evaluate(request,costs,delivery)).Message);
        var foreign=new Recipient("private-foreign","model-one");
        Assert.Throws<ArgumentException>(()=>RacCorporateDepartmentCostReview.Evaluate(scope,
            [costs[0] with{Shares=[new Share(foreign,1)]},costs[1]],delivery));
        Assert.Throws<ArgumentException>(()=>RacCorporateDepartmentCostReview.Evaluate(scope,
            [costs[0],costs[1] with{SourceKey=costs[0].SourceKey}],delivery));
        Assert.Throws<ArgumentException>(()=>RacCorporateDepartmentCostReview.Evaluate(scope,costs,
            [delivery[0],delivery[1] with{AcceptedDeliveries=7},delivery[2]]));
    }
}