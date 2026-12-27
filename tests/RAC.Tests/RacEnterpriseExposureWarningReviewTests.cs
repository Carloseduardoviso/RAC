using RAC.Application;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacEnterpriseExposureWarningReviewTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,14,0,0,TimeSpan.Zero);
    private const string Entity="fictional-entity-a";
    private static readonly TimeSpan Age=TimeSpan.FromHours(2);
    private static string Hash(char c)=>new(c,64);
    private static RacEarlyWarningAssessment.Rule[] Rules()=>
        [new("MACRO",Age,["fixture-source-a"]),new("LIQUIDITY",Age,["fixture-source-b"])];
    private static RacEarlyWarningAssessment.Observation[] Signals()=>
        [new("MACRO","fixture-source-a",Hash('A'),Now.AddMinutes(-30),Now.AddMinutes(-20),"ALERT",
            new(true,true,true,true,true,true)),
         new("LIQUIDITY","fixture-source-b",Hash('B'),Now.AddMinutes(-35),Now.AddMinutes(-25),"WATCH",
            new(true,true,true,true,true,true))];
    private static RacEnterpriseExposureWarningReview.Exposure[] Exposures()=>
        [new(Entity,"exposure-a","MACRO",Hash('1'),Now.AddMinutes(-40),Now.AddMinutes(-35),Now.AddHours(1),Hash('A')),
         new(Entity,"exposure-b","LIQUIDITY",Hash('2'),Now.AddMinutes(-50),Now.AddMinutes(-45),Now.AddHours(1),Hash('B'))];

    private static string Pin(IReadOnlyList<RacEarlyWarningAssessment.Rule> rules,
        IReadOnlyList<RacEarlyWarningAssessment.Observation> signals)
        =>RacEarlyWarningAssessment.Evaluate(rules,signals,Now).EvidenceSha256;

    private static RacEnterpriseExposureWarningReview.Assessment Review(
        IReadOnlyList<RacEnterpriseExposureWarningReview.Exposure>? exposures=null,
        IReadOnlyList<RacEarlyWarningAssessment.Rule>? rules=null,
        IReadOnlyList<RacEarlyWarningAssessment.Observation>? signals=null,
        string? expectedPin=null,TimeSpan? maxAge=null,DateTimeOffset? asOf=null)
    {
        var r=rules??Rules();var s=signals??Signals();
        return RacEnterpriseExposureWarningReview.Evaluate(Entity,asOf??Now,maxAge??Age,
            expectedPin??Pin(r,s),exposures??Exposures(),r,s);
    }

    [Fact]
    public void Complete_synthetic_metadata_links_only_declared_exact_accepted_signal()
    {
        var result=Review();
        Assert.Equal("DECLARED_EXPOSURE_REVIEW_ONLY",result.Status);
        Assert.Equal("ALERT_REVIEW_REQUIRED",result.WarningState);
        Assert.True(result.WarningComplete);
        Assert.Equal(Pin(Rules(),Signals()),result.WarningEvidenceSha256);
        Assert.NotNull(result.ReviewEvidenceSha256);
        Assert.Empty(result.Reasons);
        Assert.Equal(2,result.Links.Count);
        var a=Assert.Single(result.Links,x=>x.ExposureId=="exposure-a");
        Assert.Equal(Entity,a.EntityId);
        Assert.Equal("MACRO",a.Domain);
        Assert.Equal(Hash('1'),a.ExposureEvidenceSha256);
        Assert.Equal(Hash('A'),a.WarningSourceSha256);
        Assert.Equal("ALERT",a.DeclaredWarningSeverity);
        var b=Assert.Single(result.Links,x=>x.ExposureId=="exposure-b");
        Assert.Equal("LIQUIDITY",b.Domain);
        Assert.Equal(Hash('B'),b.WarningSourceSha256);
        Assert.Equal("WATCH",b.DeclaredWarningSeverity);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Missing_or_foreign_entity_exposure_never_reports_usable_projection_or_foreign_content()
    {
        AssertBlocked(Review(exposures:[]),"EXPOSURE_EVIDENCE_MISSING_OR_INVALID");
        var rows=Exposures();
        rows[1]=rows[1] with {EntityId="fictional-foreign-secret",ExposureId="foreign-secret-id",EvidenceSha256=Hash('F')};
        var result=Review(exposures:rows);
        AssertBlocked(result,"EXPOSURE_EVIDENCE_MISSING_OR_INVALID");
        var json=JsonSerializer.Serialize(result);
        Assert.DoesNotContain("fictional-foreign-secret",json);
        Assert.DoesNotContain("foreign-secret-id",json);
        Assert.DoesNotContain(Hash('F'),json);
    }

    [Fact]
    public void Wrong_domain_or_absent_source_digest_cannot_fall_back_to_same_domain_or_other_signal()
    {
        var rows=Exposures();
        rows[0]=rows[0] with {Domain="LIQUIDITY"};
        AssertBlocked(Review(exposures:rows),"DECLARED_WARNING_LINK_NOT_FOUND");
        rows=Exposures();
        rows[0]=rows[0] with {WarningSourceSha256=Hash('F')};
        AssertBlocked(Review(exposures:rows),"DECLARED_WARNING_LINK_NOT_FOUND");
    }

    [Fact]
    public void Recomputed_warning_pin_detects_changed_input_and_wrong_expected_digest()
    {
        var pin=Pin(Rules(),Signals());
        var signals=Signals();
        signals[0]=signals[0] with {Severity="WATCH"};
        AssertBlocked(Review(signals:signals,expectedPin:pin),"WARNING_EVIDENCE_MISMATCH");
        AssertBlocked(Review(expectedPin:Hash('F')),"WARNING_EVIDENCE_MISMATCH");
    }

    [Fact]
    public void Stale_future_expired_or_unavailable_exposure_blocks_entire_link_projection()
    {
        var rows=Exposures();
        rows[1]=rows[1] with {ObservedUtc=Now.AddHours(-3)};
        AssertBlocked(Review(exposures:rows),"EXPOSURE_EVIDENCE_MISSING_OR_INVALID");
        rows=Exposures();
        rows[1]=rows[1] with {ObservedUtc=Now.AddMinutes(1),AvailableUtc=Now.AddMinutes(2)};
        AssertBlocked(Review(exposures:rows),"EXPOSURE_EVIDENCE_MISSING_OR_INVALID");
        rows=Exposures();
        rows[1]=rows[1] with {AvailableUtc=Now.AddTicks(1)};
        AssertBlocked(Review(exposures:rows),"EXPOSURE_EVIDENCE_MISSING_OR_INVALID");
        rows=Exposures();
        rows[1]=rows[1] with {ExpiresUtc=Now};
        AssertBlocked(Review(exposures:rows),"EXPOSURE_EVIDENCE_MISSING_OR_INVALID");
    }

    [Fact]
    public void Exact_duplicate_is_idempotent_but_conflicting_exposure_identity_blocks()
    {
        var rows=Exposures();
        var baseline=Review();
        var duplicate=Review(exposures:[..rows,rows[0]]);
        Assert.Equal(baseline.ReviewEvidenceSha256,duplicate.ReviewEvidenceSha256);
        Assert.Equal(2,duplicate.Links.Count);
        AssertBlocked(Review(exposures:[..rows,rows[0] with {EvidenceSha256=Hash('3')}]),
            "CONFLICTING_EXPOSURE_ID");
    }

    [Fact]
    public void Incomplete_or_divergent_warning_preserves_alert_state_but_does_not_project_links()
    {
        var signals=Signals();
        var incomplete=Review(signals:[signals[0]]);
        AssertBlocked(incomplete,"WARNING_EVIDENCE_INCOMPLETE");
        Assert.Equal("ALERT_REVIEW_REQUIRED",incomplete.WarningState);
        Assert.False(incomplete.WarningComplete);
        Assert.Equal(Pin(Rules(),[signals[0]]),incomplete.WarningEvidenceSha256);
        var divergent=Review(signals:[..signals,signals[0] with {Severity="NORMAL",SourceSha256=Hash('C')}]);
        AssertBlocked(divergent,"WARNING_EVIDENCE_INCOMPLETE");
        Assert.Equal("ALERT_REVIEW_REQUIRED",divergent.WarningState);
        Assert.False(divergent.WarningComplete);
    }

    [Fact]
    public void Canonical_order_utc_and_bounded_request_preserve_exact_documentary_digest()
    {
        var expected=Review();
        var offset=TimeSpan.FromHours(-4);
        var rows=Exposures().Reverse().Select(x=>x with {ObservedUtc=x.ObservedUtc.ToOffset(offset),
            AvailableUtc=x.AvailableUtc.ToOffset(offset),ExpiresUtc=x.ExpiresUtc.ToOffset(offset)}).ToArray();
        var signals=Signals().Reverse().Select(x=>x with {EffectiveUtc=x.EffectiveUtc.ToOffset(offset),
            PublishedUtc=x.PublishedUtc.ToOffset(offset)}).ToArray();
        var actual=Review(exposures:rows,rules:Rules().Reverse().ToArray(),signals:signals,asOf:Now.ToOffset(offset));
        Assert.Equal(expected.ReviewEvidenceSha256,actual.ReviewEvidenceSha256);
        Assert.Equal(expected.WarningEvidenceSha256,actual.WarningEvidenceSha256);
        AssertBlocked(Review(exposures:Enumerable.Repeat(rows[0],1001).ToArray()),
            "EXPOSURE_EVIDENCE_MISSING_OR_INVALID");
        Assert.Throws<ArgumentException>(()=>Review(maxAge:TimeSpan.Zero));
        Assert.Throws<ArgumentException>(()=>Review(asOf:default(DateTimeOffset)));
    }

    private static void AssertBlocked(RacEnterpriseExposureWarningReview.Assessment result,string reason)
    {
        Assert.Equal("EXPOSURE_WARNING_REVIEW_BLOCKED",result.Status);
        Assert.Contains(reason,result.Reasons);
        Assert.Empty(result.Links);
        Assert.Null(result.ReviewEvidenceSha256);
        AssertNoAuthority(result);
    }

    private static void AssertNoAuthority(RacEnterpriseExposureWarningReview.Assessment result)
    {
        Assert.False(result.SourceAuthenticated);
        Assert.False(result.CausalEffectEstablished);
        Assert.False(result.ForecastGenerated);
        Assert.False(result.RecommendationProvided);
        Assert.False(result.NotificationAuthorized);
        Assert.False(result.RiskChangeAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}
