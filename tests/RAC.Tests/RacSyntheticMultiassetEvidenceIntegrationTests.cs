using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using Corp=RAC.Application.RacCorporateActionProjection;
using Csv=RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Tests;

/// <summary>Offline combined evidence exercise for 11.33, not autonomous management or PAPER runtime.</summary>
public sealed class RacSyntheticMultiassetEvidenceIntegrationTests
{
    private static readonly DateTimeOffset Start=new(2026,1,1,0,0,0,TimeSpan.Zero),Cutoff=Start.AddDays(9);
    private static readonly RacInstrumentIdentity Equity=new("B3","FIXT3",RacAssetClass.Equity,"BRL",null);
    private static readonly string Digest=new('A',64);
    private static readonly Corp.Position Position=new(Guid.Parse("10000000-0000-4000-8000-000000000001"),
        Guid.Parse("20000000-0000-4000-8000-000000000001"),"PAPER",Equity,100,1300.25m,Start);
    private static readonly Corp.ActionReceipt Action=new("fixture_split",Equity,"SPLIT",2,1,
        Start.AddDays(3),Start.AddDays(1),Start.AddDays(2),"fixture_source",Digest);
    private static readonly RacInstrumentRevision Listing=new(Equity,1,"fixture_catalog",Digest,Start,Start,Start,
        null,"fixture_calendar",2,0,.01m,1m,2);
    private static readonly RacDistributionRevision Notice=new(Equity,1,"fixture_event",1,"fixture_source",Digest,
        RacDistributionKind.Dividend,RacDistributionState.Estimated,.2m,new(2026,1,12),new(2026,1,30),
        Start.AddDays(2),Start.AddDays(3));
    private static readonly RacExecutiveReportPeriods.Window Period=new(new(2026,1,1),new(2026,1,10));
    private static string Statement(int closing=1300)=>
        $"source,account,currency,start,end,opening,closing,count\nSYNTH_SOURCE,SYNTH_ACCOUNT,BRL,2026-01-01,2026-01-10,1000,{closing},2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static Csv.Report Report(Corp.Projection projection,RacDistributionTimelineSnapshot notices,
        RacPatrimonialCashFlowAudit.Report statement,bool includeStatement=true)
    {
        Csv.MetricKey[] keys=[new(Csv.Category.Assets,"demo-event-count","COUNT"),
            new(Csv.Category.Distributions,"demo-notice-count","COUNT"),
            new(Csv.Category.Operations,"demo-statement-count","COUNT")];
        var request=new Csv.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-multiasset",Period,keys);
        var rows=new List<Csv.Observation>
        {
            new("PAPER_DEMO",request.Portfolio,Period,keys[0],projection.ProjectedQuantity.HasValue?projection.AppliedEvents.Count:null,
                projection.ProjectedQuantity.HasValue,projection.EvidenceSha256??Hash(projection)),
            new("PAPER_DEMO",request.Portfolio,Period,keys[1],notices.Events.Count,
                notices.Findings.Count==0,notices.EvidenceSha256)
        };
        if(includeStatement)rows.Add(new("PAPER_DEMO",request.Portfolio,Period,keys[2],statement.Accounts.Count,
            statement.Reconciled,statement.EvidenceSha256));
        return Csv.Build(request,rows);
    }
    private static Corp.Projection Project(params Corp.ActionReceipt[] rows)=>Corp.Build(Position,rows,Cutoff);
    private static RacDistributionTimelineSnapshot Timeline(params RacDistributionRevision[] rows)=>
        RacDistributionTimeline.Build([Listing],rows,Cutoff,TimeSpan.FromDays(30));

    [Fact]
    public void Corporate_event_and_notice_and_reconciled_statement_produce_only_declared_evidence_report()
    {
        var p=Project(Action);var t=Timeline(Notice);var s=RacSyntheticStatementImport.Evaluate(Statement());
        Assert.Equal(200L,p.ProjectedQuantity);
        Assert.Equal(1300.25m,p.TotalCostBasis);
        Assert.Single(t.Events);Assert.True(s.Reconciled);
        Assert.False(p.EntitlementVerified);Assert.False(p.TaxTreatmentVerified);
        Assert.False(t.ReceiptVerified);Assert.False(s.CustodyVerified);
        var r=Report(p,t,s);
        Assert.Equal("DECLARED_REPORT_ONLY",r.Status);Assert.NotNull(r.Csv);
        Assert.False(r.TradingAuthorized);Assert.False(r.RealDataVerified);
    }

    [Fact]
    public void Future_publication_does_not_rewrite_the_offline_report()
    {
        var p=Project(Action);var t=Timeline(Notice);var s=RacSyntheticStatementImport.Evaluate(Statement());
        var future=Action with{EventId="fixture_future",EffectiveUtc=Cutoff.AddDays(2),ObservedUtc=Cutoff.AddDays(1),AvailableUtc=Cutoff.AddDays(1)};
        var futureNotice=Notice with{Revision=2,State=RacDistributionState.Announced,ObservedUtc=Cutoff.AddDays(1),AvailableUtc=Cutoff.AddDays(1)};
        Assert.Equal(Report(p,t,s).EvidenceSha256,Report(Project(Action,future),Timeline(Notice,futureNotice),s).EvidenceSha256);
    }

    [Fact]
    public void Fractional_position_requires_reconciliation_and_withholds_export()
    {
        var grouped=Corp.Build(Position with{Quantity=101},[Action with{Kind="GROUPING",Numerator=1,Denominator=10}],Cutoff);
        Assert.Equal("FRACTIONAL_RECONCILIATION_REQUIRED",grouped.Reason);
        var r=Report(grouped,Timeline(Notice),RacSyntheticStatementImport.Evaluate(Statement()));
        Assert.Null(r.Csv);Assert.Contains("UNRECONCILED_METRIC:demo-event-count",r.Findings);
    }

    [Fact]
    public void Disputed_distribution_revision_or_mismatched_statement_withholds_export()
    {
        var conflict=Timeline(Notice,Notice with{DeclaredAmountPerUnit=.3m});
        Assert.Empty(conflict.Events);
        var r=Report(Project(Action),conflict,RacSyntheticStatementImport.Evaluate(Statement(1400)));
        Assert.Null(r.Csv);
        Assert.Contains("UNRECONCILED_METRIC:demo-notice-count",r.Findings);
        Assert.Contains("UNRECONCILED_METRIC:demo-statement-count",r.Findings);
    }

    [Fact]
    public void Missing_cash_statement_is_not_treated_as_zero()
    {
        var r=Report(Project(Action),Timeline(Notice),RacSyntheticStatementImport.Evaluate(Statement()),false);
        Assert.Null(r.Csv);Assert.Contains("MISSING_METRIC:demo-statement-count",r.Findings);
        Assert.False(r.TradingAuthorized);
    }
}
