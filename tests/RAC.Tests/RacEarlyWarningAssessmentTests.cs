using RAC.Application;

namespace RAC.Tests;

public sealed class RacEarlyWarningAssessmentTests
{
    private static readonly DateTimeOffset AsOf=DateTimeOffset.Parse("2026-12-22T13:00:00Z");
    private static RacEarlyWarningAssessment.Rule Rule(string domain,params string[] sources) =>
        new(domain,TimeSpan.FromHours(2),sources);
    private static RacEarlyWarningAssessment.Observation Signal(string domain,string source,char digest,string severity,
        DateTimeOffset? effective=null,DateTimeOffset? published=null,bool? provenance=true) =>
        new(domain,source,new string(digest,64),effective??AsOf.AddMinutes(-30),published??AsOf.AddMinutes(-20),
            severity,new ResearchSourceReliability.Evidence(provenance,true,true,true,true,true));

    [Fact]
    public void Accepted_alert_survives_missing_domain_but_never_authorizes_action()
    {
        var result=RacEarlyWarningAssessment.Evaluate([Rule("MACRO","bc"),Rule("LIQUIDITY","market")],
            [Signal("MACRO","bc",'A',"ALERT")],AsOf);
        Assert.Equal("ALERT_REVIEW_REQUIRED",result.State);
        Assert.False(result.Complete);
        Assert.Contains("LIQUIDITY",result.MissingDomains);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.RiskChangeAuthorized);
        Assert.False(result.NotificationAuthorized);
        Assert.False(result.CrisisConfirmed);
    }

    [Fact]
    public void Unauthorized_or_unknown_provenance_is_not_an_accepted_alert()
    {
        var result=RacEarlyWarningAssessment.Evaluate([Rule("MACRO","bc")],
            [Signal("MACRO","impostor",'A',"ALERT"),Signal("MACRO","bc",'B',"ALERT",provenance:null)],AsOf);
        Assert.Equal("EVIDENCE_INCOMPLETE",result.State);
        Assert.Contains("SOURCE_NOT_ALLOWED",result.Reasons);
        Assert.Contains("PROVENANCE_NOT_REPORTED",result.Reasons);
        Assert.Empty(result.Accepted);
    }

    [Fact]
    public void Fresh_publication_cannot_make_old_or_future_data_timely()
    {
        var result=RacEarlyWarningAssessment.Evaluate([Rule("MACRO","a","b","c")],
            [Signal("MACRO","a",'A',"ALERT",effective:AsOf.AddHours(-3)),
             Signal("MACRO","b",'B',"ALERT",published:AsOf.AddSeconds(1)),
             Signal("MACRO","c",'C',"ALERT",effective:AsOf.AddMinutes(-5))],AsOf);
        Assert.Equal("EVIDENCE_INCOMPLETE",result.State);
        Assert.Contains("STALE_EVIDENCE",result.Reasons);
        Assert.Contains("INVALID_POINT_IN_TIME",result.Reasons);
        Assert.Empty(result.Accepted);
    }

    [Fact]
    public void Divergence_is_visible_and_not_downgraded_to_normality()
    {
        var result=RacEarlyWarningAssessment.Evaluate([Rule("COUNTERPARTY","a","b")],
            [Signal("COUNTERPARTY","a",'A',"NORMAL"),Signal("COUNTERPARTY","b",'B',"ALERT")],AsOf);
        Assert.Equal("ALERT_REVIEW_REQUIRED",result.State);
        Assert.Contains("COUNTERPARTY",result.DivergentDomains);
        Assert.Contains("DIVERGENT_SIGNALS",result.Reasons);
        Assert.Equal(2,result.Accepted.Count);
        Assert.False(result.CrisisConfirmed);
    }

    [Fact]
    public void Duplicate_and_aliased_evidence_cannot_amplify_alert_count()
    {
        var row=Signal("LIQUIDITY","a",'A',"WATCH");
        var result=RacEarlyWarningAssessment.Evaluate([Rule("LIQUIDITY","a","b")],
            [row,row,Signal("LIQUIDITY","b",'A',"WATCH")],AsOf);
        Assert.Equal("WATCH_REVIEW_REQUIRED",result.State);
        Assert.Single(result.Accepted);
        Assert.Equal(2,result.Accepted[0].DeclaredSources.Count);
    }

    [Fact]
    public void One_source_with_conflicting_versions_abstains_without_erasing_declared_alert()
    {
        var result=RacEarlyWarningAssessment.Evaluate([Rule("REGULATION","a")],
            [Signal("REGULATION","a",'A',"NORMAL"),Signal("REGULATION","a",'B',"ALERT")],AsOf);
        Assert.Equal("ALERT_REVIEW_REQUIRED",result.State);
        Assert.False(result.Complete);
        Assert.Contains("SOURCE_VERSION_AMBIGUOUS",result.Reasons);
        Assert.Contains("REGULATION",result.DivergentDomains);
    }

    [Fact]
    public void Complete_normal_evidence_is_only_a_declared_snapshot_and_hash_is_stable()
    {
        RacEarlyWarningAssessment.Rule[] rules=[Rule("MACRO","bc"),Rule("INCOME","market")];
        RacEarlyWarningAssessment.Observation[] signals=[Signal("MACRO","bc",'A',"NORMAL"),Signal("INCOME","market",'B',"NORMAL")];
        var a=RacEarlyWarningAssessment.Evaluate(rules,signals,AsOf);
        var b=RacEarlyWarningAssessment.Evaluate(rules.Reverse().ToArray(),signals.Reverse().ToArray(),AsOf);
        Assert.Equal("REPORTED_NORMAL_ONLY",a.State);
        Assert.True(a.Complete);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.False(a.CrisisConfirmed);
        Assert.False(a.RiskChangeAuthorized);
    }

    [Fact]
    public void Invalid_dimensions_or_undeclared_domain_do_not_report_normality()
    {
        Assert.Throws<ArgumentException>(()=>RacEarlyWarningAssessment.Evaluate([Rule("MACRO","a"),Rule("MACRO","b")],[],AsOf));
        Assert.Throws<ArgumentException>(()=>RacEarlyWarningAssessment.Evaluate([Rule("UNKNOWN","a")],[],AsOf));
        var result=RacEarlyWarningAssessment.Evaluate([Rule("MACRO","a")],[Signal("LIQUIDITY","a",'A',"ALERT")],AsOf);
        Assert.Equal("EVIDENCE_INCOMPLETE",result.State);
        Assert.Contains("DOMAIN_NOT_DECLARED",result.Reasons);
        Assert.Empty(result.Accepted);
    }
}
