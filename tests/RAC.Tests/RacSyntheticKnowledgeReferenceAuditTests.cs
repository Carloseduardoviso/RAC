using Audit=RAC.Application.RacSyntheticKnowledgeReferenceAudit;
namespace RAC.Tests;

public sealed class RacSyntheticKnowledgeReferenceAuditTests
{
    private static readonly DateOnly Day=new(2026,12,1);
    private static readonly Audit.Source S=new("demo-source",1,Day,new string('A',64));
    private static readonly Audit.Review R=new("demo-review",S.Id,1,Day.AddDays(1),"ACCEPTED_DECLARATION");
    private static readonly Audit.Reference D=new("demo-decision",R.Id,Day.AddDays(2),"DECISION_REFERENCE");
    private static readonly Audit.Reference K=new("demo-summary",R.Id,Day.AddDays(3),"SUMMARY_REFERENCE");
    private static Audit.Report Inspect(Audit.Source[] sources,Audit.Review[] reviews,Audit.Reference[] refs)=>
        Audit.Inspect("SYNTHETIC_ONLY",Day.AddDays(5),sources,reviews,refs);

    [Fact]
    public void Manual_decision_and_summary_references_bind_to_declared_source_version()
    {
        var report=Inspect([S],[R],[D,K]);
        Assert.Equal(2,report.Rows.Count);
        Assert.All(report.Rows,row=>{Assert.True(row.Consistent);Assert.Equal(S.Id,row.SourceId);Assert.Equal(1,row.SourceVersion);});
        Assert.False(report.IndependentValidationVerified);
        Assert.False(report.KnowledgeRetrieved);
        Assert.False(report.InfluenceVerified);
        Assert.False(report.ExecutionAuthorized);
    }

    [Fact]
    public void Missing_review_or_exact_source_version_is_visible()
    {
        var report=Inspect([S],[R with{SourceVersion=2}],[D,K with{ReviewId="demo-missing"}]);
        Assert.Contains("SOURCE_VERSION_MISSING",report.Rows.Single(x=>x.ReferenceId==D.Id).Findings);
        Assert.Contains("REVIEW_MISSING",report.Rows.Single(x=>x.ReferenceId==K.Id).Findings);
        Assert.All(report.Rows,x=>Assert.False(x.Consistent));
    }

    [Fact]
    public void Rejected_review_and_reverse_chronology_remain_inconsistent()
    {
        var report=Inspect([S],[R with{Status="REJECTED_DECLARATION"}],[D with{RecordedOn=Day},K]);
        Assert.Contains("REVIEW_NOT_ACCEPTED",report.Rows[0].Findings);
        Assert.Contains("CHRONOLOGY_INVALID",report.Rows[0].Findings);
        Assert.False(report.Rows[1].Consistent);
    }

    [Fact]
    public void Source_review_and_reference_dates_are_checked_against_as_of()
    {
        var report=Inspect([S with{PublishedOn=Day.AddDays(10)}],[R],[D,K with{RecordedOn=Day.AddDays(6)}]);
        Assert.All(report.Rows,x=>Assert.False(x.Consistent));
        Assert.Contains("CHRONOLOGY_INVALID",report.Rows[0].Findings);
        Assert.Contains("REFERENCE_AFTER_AS_OF",report.Rows[1].Findings);
    }

    [Fact]
    public void Rejects_real_identifiers_duplicates_and_unknown_labels()
    {
        Assert.Throws<ArgumentException>(()=>Audit.Inspect("LIVE",Day,[S],[R],[D]));
        Assert.Throws<ArgumentException>(()=>Inspect([S with{Id="actual-client"}],[R],[D]));
        Assert.Throws<ArgumentException>(()=>Inspect([S,S],[R],[D]));
        Assert.Throws<ArgumentException>(()=>Inspect([S],[R,R],[D]));
        Assert.Throws<ArgumentException>(()=>Inspect([S],[R],[D,D]));
        Assert.Throws<ArgumentException>(()=>Inspect([S],[R],[D with{Kind="EXECUTE"}]));
    }

    [Fact]
    public void Input_order_does_not_change_fingerprint_and_revision_is_not_silently_replaced()
    {
        var second=S with{Version=2,PublishedOn=Day.AddDays(1),ContentSha256=new string('B',64)};
        var a=Inspect([S,second],[R],[D,K]);
        var b=Inspect([second,S],[R],[K,D]);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.All(a.Rows,x=>Assert.Equal(1,x.SourceVersion));
        var c=Inspect([second],[R],[D,K]);
        Assert.NotEqual(a.EvidenceSha256,c.EvidenceSha256);
        Assert.All(c.Rows,x=>Assert.False(x.Consistent));
    }
}
