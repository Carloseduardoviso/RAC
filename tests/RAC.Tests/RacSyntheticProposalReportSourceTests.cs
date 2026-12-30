using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacSyntheticProposalReview;
using Source=RAC.Application.RacSyntheticProposalReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticProposalReportSourceTests
{
    private static readonly Window January = new(new(2028,1,1),new(2028,2,1));
    private static readonly Proposal A = new("demo-a",1000,1500,RiskLabel.Low,"demo-protocol",0.1m,
        [new("demo-a-observation-1",10m),new("demo-a-observation-2",10.1m)]);
    private static readonly Proposal B = new("demo-b",2000,null,RiskLabel.Medium,"demo-protocol",0.1m,
        [new("demo-b-observation-1",10m),new("demo-b-observation-2",11m)]);
    private static readonly Proposal C = new("demo-c",3000,4000,RiskLabel.Unknown,"demo-protocol",0.1m,
        [new("demo-c-observation-1",10m)]);
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(params Proposal[] proposals)=>
        Source.Build("PAPER_DEMO","demo-executive",January,proposals);

    [Fact]
    public void Declared_risk_counts_are_separate_from_consistency_counts()
    {
        var rows=Build(A,B,C).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(8,rows.Count);
        Assert.Equal(3m,rows["demo-proposals-reviewed"]);
        Assert.Equal(1m,rows["demo-proposal-risk-low"]);
        Assert.Equal(1m,rows["demo-proposal-risk-medium"]);
        Assert.Equal(0m,rows["demo-proposal-risk-high"]);
        Assert.Equal(1m,rows["demo-proposal-risk-unknown"]);
        Assert.Equal(1m,rows["demo-proposal-within-tolerance"]);
        Assert.Equal(1m,rows["demo-proposal-outside-tolerance"]);
        Assert.Equal(1m,rows["demo-proposal-insufficient-observations"]);
    }

    [Fact]
    public void Source_evidence_is_invariant_to_order_and_binds_declared_observations()
    {
        Assert.Equal(Build(A,B),Build(B,A with { Observations=A.Observations.Reverse().ToArray() }));
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Build(A with { Observations=[new("demo-one",10m),new("demo-two",10.2m)] })[0].EvidenceSha256);
        Assert.All(Build(A),x=>Assert.Equal(64,x.EvidenceSha256.Length));
    }

    [Fact]
    public void Missing_observations_are_descriptive_not_within_tolerance()
    {
        var rows=Build(A with { Observations=[] }).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(1m,rows["demo-proposal-insufficient-observations"]);
        Assert.Equal(0m,rows["demo-proposal-within-tolerance"]);
        Assert.Equal(0m,rows["demo-proposal-outside-tolerance"]);
    }

    [Fact]
    public void Invalid_fixture_inputs_are_rejected()
    {
        Assert.Throws<ArgumentException>(()=>Build());
        Assert.Throws<ArgumentException>(()=>Build(A,A));
        Assert.Throws<ArgumentException>(()=>Build(A with { Id="external-a" }));
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","demo-executive",January,[A]));
        Assert.Throws<ArgumentException>(()=>Source.Build("PAPER_DEMO","external-executive",January,[A]));
        Assert.Throws<ArgumentException>(()=>Source.Build("PAPER_DEMO","demo-executive",new Window(new(2028,2,1),new(2028,2,1)),[A]));
    }

    [Fact]
    public void Existing_portal_risk_preview_reconciles_and_exposes_the_proposals_in_both_months()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Risks]));
        Assert.NotNull(preview.Package.Zip);
        Assert.Equal(18,preview.Metrics.Count);
        Assert.All(preview.Metrics,m=>Assert.Equal("Risks",m.Category));
        Assert.Contains(preview.Metrics,m=>m.Period==January&&m.Name=="demo-proposals-reviewed"&&m.Value=="3");
        Assert.Contains(preview.Metrics,m=>m.Period==January&&m.Name=="demo-proposal-risk-unknown"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period==January&&m.Name=="demo-proposal-outside-tolerance"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-proposal-risk-high"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-proposal-insufficient-observations"&&m.Value=="0");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
    }
}