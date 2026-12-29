using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using System.Globalization;
namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportTests
{
    private static readonly RacExecutiveReportPeriods.Window Period=new(new(2027,1,1),new(2027,2,1));
    private static readonly MetricKey A=new(Category.Costs,"demo-cost","BRL");
    private static readonly MetricKey B=new(Category.Operations,"demo-count","COUNT");
    private static Request Plan()=>new("SYNTHETIC_ONLY","PAPER_DEMO","demo-wallet",Period,[A,B]);
    private static Observation[] Rows()=>[
        new("PAPER_DEMO","demo-wallet",Period,A,1250.5m,true,new string('A',64)),
        new("PAPER_DEMO","demo-wallet",Period,B,3m,true,new string('B',64))];

    [Fact]
    public void Csv_contains_reconciled_declared_metrics_and_explicit_scope()
    {
        var r=Build(Plan(),Rows());
        Assert.Equal("DECLARED_REPORT_ONLY",r.Status);
        var lines=r.Csv!.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3,lines.Length);
        Assert.Equal("environment,portfolio,start_inclusive,end_exclusive,category,metric,unit,value,evidence_sha256",lines[0]);
        Assert.Contains(lines,x=>x=="PAPER_DEMO,demo-wallet,2027-01-01,2027-02-01,Costs,demo-cost,BRL,1250.5,"+new string('A',64));
        Assert.Contains(lines,x=>x=="PAPER_DEMO,demo-wallet,2027-01-01,2027-02-01,Operations,demo-count,COUNT,3,"+new string('B',64));
        Assert.False(r.RealDataVerified);Assert.False(r.ReportDelivered);Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Missing_unreconciled_or_unknown_metric_withholds_the_whole_export()
    {
        var rows=Rows();
        var missing=Build(Plan(),rows[..1]);Assert.Null(missing.Csv);Assert.Contains("MISSING_METRIC:demo-count",missing.Findings);
        var blocked=Build(Plan(),[rows[0] with{Reconciled=false},rows[1]]);Assert.Null(blocked.Csv);
        Assert.Contains("UNRECONCILED_METRIC:demo-cost",blocked.Findings);
        var unknown=Build(Plan(),[rows[0] with{Value=null},rows[1]]);Assert.Null(unknown.Csv);
        Assert.Contains("UNKNOWN_METRIC:demo-cost",unknown.Findings);
    }

    [Fact]
    public void Scope_and_period_mismatch_cannot_be_consolidated()
    {
        var rows=Rows();
        Assert.Throws<ArgumentException>(()=>Build(Plan(),[rows[0] with{Portfolio="demo-other"},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Build(Plan(),[rows[0] with{Environment="TRAINING_DEMO"},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Build(Plan(),[rows[0] with{Period=Period with{EndExclusive=new(2027,3,1)}},rows[1]]));
    }

    [Fact]
    public void Canonical_csv_and_digest_are_order_and_culture_invariant()
    {
        var rows=Rows();var a=Build(Plan(),rows);
        var prior=CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("pt-BR");
            var b=Build(Plan() with{Expected=[B,A]},rows.Reverse().ToArray());
            Assert.Equal(a.Csv,b.Csv);Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        }
        finally{CultureInfo.CurrentCulture=prior;}
    }

    [Fact]
    public void Conflicts_and_extra_metrics_are_not_silently_exported()
    {
        var rows=Rows();
        var conflict=Build(Plan(),[..rows,rows[0] with{Value=999m}]);
        Assert.Null(conflict.Csv);Assert.Contains("CONFLICTING_METRIC:demo-cost",conflict.Findings);
        Assert.Throws<ArgumentException>(()=>Build(Plan(),[..rows,rows[0] with{Metric=A with{Name="demo-foreign"}}]));
    }

    [Fact]
    public void Rejects_live_or_unsafe_labels_and_invalid_numeric_counts()
    {
        var plan=Plan();var rows=Rows();
        Assert.Throws<ArgumentException>(()=>Build(plan with{Mode="LIVE"},rows));
        Assert.Throws<ArgumentException>(()=>Build(plan with{Portfolio="=formula"},rows));
        Assert.Throws<ArgumentException>(()=>Build(plan with{Expected=[A with{Name="=formula"},B]},rows));
        Assert.Throws<ArgumentException>(()=>Build(plan,[rows[0],rows[1] with{Value=-1m}]));
        Assert.Throws<ArgumentException>(()=>Build(plan,[rows[0],rows[1] with{Value=1.5m}]));
    }
}
