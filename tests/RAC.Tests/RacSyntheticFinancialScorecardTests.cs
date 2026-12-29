using RAC.Application;
using static RAC.Application.RacSyntheticFinancialScorecard;
namespace RAC.Tests;

public sealed class RacSyntheticFinancialScorecardTests
{
    private static readonly RacExecutiveReportPeriods.Window Period=new(new(2027,1,1),new(2027,2,1));
    private static readonly Scope A=new("PAPER_DEMO","demo-wallet","demo-method-a","BRL"),
        B=new("TRAINING_DEMO","demo-wallet","demo-method-b","USD");
    private static Observation[] Rows()=>[
        new(A,Period,10000,2000,500,800,100,12200,true,new string('A',64)),
        new(B,Period,5000,0,0,-300,20,4680,true,new string('B',64))];
    private static Report Run(Observation[] rows)=>Build("SYNTHETIC_ONLY",Period,[A,B],rows);

    [Fact]
    public void Reconciled_rows_separate_external_movements_costs_and_net_result()
    {
        var r=Run(Rows());Assert.Equal("DECLARED_SCORECARD_ONLY",r.Status);
        Assert.Equal(2,r.Rows.Count);
        var a=Assert.Single(r.Rows,x=>x.Scope==A);var b=Assert.Single(r.Rows,x=>x.Scope==B);
        Assert.Equal(1500L,a.NetExternalMinorUnits);Assert.Equal(700L,a.NetResultMinorUnits);
        Assert.Equal(12200L,a.ClosingMinorUnits);Assert.Equal(-320L,b.NetResultMinorUnits);
        Assert.Equal("BRL",a.Scope.Currency);Assert.Equal("USD",b.Scope.Currency);
        Assert.False(r.RealBalancesVerified);Assert.False(r.TradingAuthorized);
        Assert.False(r.RecommendationProvided);
    }

    [Fact]
    public void Unbalanced_or_unreconciled_row_withholds_the_entire_scorecard()
    {
        var rows=Rows();
        var inconsistent=Run([rows[0] with{ClosingMinorUnits=12201},rows[1]]);
        Assert.Empty(inconsistent.Rows);Assert.Contains(inconsistent.Findings,x=>x.Contains("BALANCE_MISMATCH"));
        var declared=Run([rows[0] with{Reconciled=false},rows[1]]);
        Assert.Empty(declared.Rows);Assert.Contains(declared.Findings,x=>x.Contains("UNRECONCILED"));
    }

    [Fact]
    public void Missing_and_conflicting_scope_are_not_imputed()
    {
        var rows=Rows();var missing=Run(rows[..1]);
        Assert.Empty(missing.Rows);Assert.Contains(missing.Findings,x=>x.Contains("MISSING_SCOPE"));
        var conflict=Run([..rows,rows[0] with{ClosingMinorUnits=12300}]);
        Assert.Empty(conflict.Rows);Assert.Contains(conflict.Findings,x=>x.Contains("CONFLICTING_SCOPE"));
    }

    [Fact]
    public void Digest_is_canonical_and_binds_even_equal_net_results_with_different_costs()
    {
        var rows=Rows();var r=Run(rows);
        Assert.Equal(r.EvidenceSha256,Build("SYNTHETIC_ONLY",Period,[B,A],rows.Reverse().ToArray()).EvidenceSha256);
        Assert.Equal(r.EvidenceSha256,Run([..rows,rows[0]]).EvidenceSha256);
        var changed=Run([rows[0] with{GrossResultMinorUnits=900,CostsMinorUnits=200},rows[1]]);
        Assert.Equal(700L,Assert.Single(changed.Rows,x=>x.Scope==A).NetResultMinorUnits);
        Assert.NotEqual(r.EvidenceSha256,changed.EvidenceSha256);
    }

    [Fact]
    public void Rejects_out_of_scope_period_live_mode_and_invalid_amounts()
    {
        var rows=Rows();
        Assert.Throws<ArgumentException>(()=>Build("LIVE",Period,[A,B],rows));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{Scope=A with{Portfolio="demo-other"}},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{Period=Period with{EndExclusive=new(2027,3,1)}},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{CostsMinorUnits=-1},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Build("SYNTHETIC_ONLY",Period,[A,A],rows));
    }
}
