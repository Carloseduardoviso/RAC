using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Member=RAC.Application.RacSyntheticUniversityCohortReview.Member;
using Source=RAC.Application.RacSyntheticUniversityCohortReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticUniversityCohortReportSourceTests
{
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static readonly DateTimeOffset AsOf=new(2028,2,1,0,0,0,TimeSpan.Zero);
    private static Member MemberOf(string id,string role,int? days=null,bool passed=true)
    {
        var plan=RacOrganizationTrainingPolicy.Create(id,role);
        var rows=days.HasValue&&plan.RequiredModules.Count>0
            ?new[]{new RacOrganizationTrainingPolicy.Observation(plan.RequiredModules[0],new string('A',64),
                passed,AsOf.AddDays(-days.Value),plan.PlanId)}
            :Array.Empty<RacOrganizationTrainingPolicy.Observation>();
        return new(id,role,rows);
    }
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(params Member[] members)=>
        Source.Build("TRAINING_DEMO","demo-cohort",Jan,members);

    [Fact]
    public void Coverage_counts_distinguish_unknown_members_and_unverified_assignment_status()
    {
        var rows=Build(MemberOf("demo-a","MARKET_DISCOVERY",1),MemberOf("demo-b","CAPITAL_ANALYSIS",91),
            MemberOf("demo-c","UNDECLARED_ROLE")).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(8,rows.Count);
        Assert.Equal(3m,rows["demo-cohort-members"]);
        Assert.Equal(2m,rows["demo-cohort-curriculum-known"]);
        Assert.Equal(1m,rows["demo-cohort-curriculum-unknown"]);
        Assert.Equal(12m,rows["demo-cohort-required-assignments"]);
        Assert.Equal(10m,rows["demo-cohort-no-declarations"]);
        Assert.Equal(1m,rows["demo-cohort-recent-unverified"]);
        Assert.Equal(1m,rows["demo-cohort-stale-declarations"]);
        Assert.Equal(0m,rows["demo-cohort-review-recommended"]);
    }

    [Fact]
    public void Negative_declaration_is_not_recent_unverified_or_certified()
    {
        var rows=Build(MemberOf("demo-a","MARKET_DISCOVERY",1,false)).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(1m,rows["demo-cohort-review-recommended"]);
        Assert.Equal(0m,rows["demo-cohort-recent-unverified"]);
    }

    [Fact]
    public void Snapshot_identity_is_order_independent_but_binds_declaration_content()
    {
        var a=MemberOf("demo-a","MARKET_DISCOVERY",1);
        var b=MemberOf("demo-b","CAPITAL_ANALYSIS");
        Assert.Equal(Build(a,b),Build(b,a));
        var changed=a with { Observations=[a.Observations[0] with { EvidenceSha256=new string('B',64) }] };
        Assert.Equal(Build(a).Select(x=>x.Value),Build(changed).Select(x=>x.Value));
        Assert.NotEqual(Build(a)[0].EvidenceSha256,Build(changed)[0].EvidenceSha256);
    }

    [Fact]
    public void Rejects_future_or_wrong_scope_while_preserving_unknown_curriculum()
    {
        var a=MemberOf("demo-a","MARKET_DISCOVERY",0);
        Assert.Throws<ArgumentException>(()=>Build(a));
        Assert.Throws<ArgumentException>(()=>Build());
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","demo-cohort",Jan,[a]));
        Assert.Throws<ArgumentException>(()=>Source.Build("TRAINING_DEMO","real-cohort",Jan,[a]));
        var row=Build(MemberOf("demo-unknown","UNDECLARED_ROLE")).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(1m,row["demo-cohort-curriculum-unknown"]);
        Assert.Equal(0m,row["demo-cohort-required-assignments"]);
    }

    [Fact]
    public void Existing_learning_preview_contains_fictional_cohort_snapshots_in_both_periods()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Learning]));
        Assert.NotNull(preview.Package.Zip);
        Assert.Equal(38,preview.Metrics.Count);
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-cohort-stale-declarations"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-cohort-curriculum-unknown"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-cohort-review-recommended"&&m.Value=="1");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
        Assert.False(preview.ReportDelivered);
    }
}