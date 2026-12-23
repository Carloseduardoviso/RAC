using RAC.Application;

namespace RAC.Tests;

public sealed class RacSyntheticMarketContextTests
{
    private static readonly DateTimeOffset AsOf = new(2027, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly string DigestA = new('A',64), DigestB = new('B',64), DigestC = new('C',64), DigestD = new('D',64);
    private static readonly ResearchSourceReliability.Evidence Declared = new(true,true,true,true,true,true);
    private static readonly RacMacroVintageSnapshot.Series Series = new("sim_inflation","sim_region","INFLATION","PERCENT","MONTHLY","NSA","sim_macro");
    private static readonly RacSyntheticMarketContext.Source[] Sources = [
        new("chain","chain_group","ON_CHAIN_ACTIVITY"), new("news_a","group_a","SENTIMENT_SCORE"), new("news_b","group_b","SENTIMENT_SCORE"), new("sim_macro","macro_group","MACRO_SERIES")];
    private static RacSyntheticMarketContext.Observation[] Rows() => [
        new("event_a","chain",DigestA,AsOf.AddMinutes(-20),AsOf.AddMinutes(-10),200m,0m,null,Declared),
        new("event_b","news_a",DigestB,AsOf.AddMinutes(-30),AsOf.AddMinutes(-20),.2m,.1m,DigestD,Declared),
        new("event_c","news_b",DigestC,AsOf.AddMinutes(-25),AsOf.AddMinutes(-15),.4m,.2m,DigestD,Declared)];
    private static RacSyntheticMarketContext.Request Request() => new("SYNTHETIC_ONLY",AsOf,60,90,Sources,DigestD,
        [new(Series,new DateOnly(2027,1,1),1)], [new(Series,new DateOnly(2027,1,1),1,2m,AsOf.AddDays(-4),AsOf.AddDays(-3),DigestA)]);
    private static void NoAuthority(RacSyntheticMarketContext.Result r)
    {
        Assert.False(r.TradingAuthorized); Assert.False(r.RecommendationProvided); Assert.False(r.SourceAuthenticated);
        Assert.False(r.ModelInferenceVerified); Assert.False(r.RiskChangeAuthorized);
    }
    private static RacSyntheticMarketContext.Result Blocked(RacSyntheticMarketContext.Request request,
        IReadOnlyList<RacSyntheticMarketContext.Observation> rows, string finding)
    {
        var r=RacSyntheticMarketContext.Evaluate(request,rows);
        Assert.Equal("SYNTHETIC_CONTEXT_ABSTAIN",r.Status); Assert.Contains(finding,r.Findings);
        Assert.Null(r.OnChainActivity); Assert.Null(r.SentimentMean); Assert.Null(r.MacroEvidenceSha256);
        NoAuthority(r); return r;
    }
    [Fact] public void Complete_declared_context_is_not_authenticated_or_a_recommendation()
    {
        var r=RacSyntheticMarketContext.Evaluate(Request(),Rows());
        Assert.Equal("DECLARED_CONTEXT_ONLY",r.Status); Assert.Equal(200m,r.OnChainActivity); Assert.Equal(.3m,r.SentimentMean);
        Assert.Equal(.2m,r.MaximumSentimentUncertainty); Assert.Empty(r.Findings); Assert.Equal(64,r.EvidenceSha256.Length);
        Assert.Equal(64,r.MacroEvidenceSha256!.Length); NoAuthority(r);
    }
    [Fact] public void Ordering_and_exact_duplicates_do_not_amplify_sentiment()
    {
        var rows=Rows(); var a=RacSyntheticMarketContext.Evaluate(Request(),rows);
        var b=RacSyntheticMarketContext.Evaluate(Request() with { Sources=Sources.Reverse().ToArray() },
            rows.Reverse().Append(rows[1]).ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256); Assert.Equal(a.SentimentMean,b.SentimentMean);
    }
    [Fact] public void Future_unavailable_values_never_influence_historical_digest()
    {
        var rows=Rows(); var a=RacSyntheticMarketContext.Evaluate(Request(),rows);
        var future=rows[1] with { EventId="future", AvailableUtc=AsOf.AddSeconds(1), Value=decimal.MaxValue, ContentSha256="BAD" };
        var b=RacSyntheticMarketContext.Evaluate(Request(),rows.Append(future).ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
    }
    [Fact] public void Repeat_payload_across_publishers_abstains()
    {
        var rows=Rows(); rows[2]=rows[2] with { ContentSha256=rows[1].ContentSha256 };
        Blocked(Request(),rows,"SENTIMENT_REPOST_CONFLICT");
    }
    [Fact] public void Shared_publisher_group_cannot_claim_independence()
    {
        var sources=Sources.ToArray(); sources[2]=sources[2] with { PublisherGroup="group_a" };
        Blocked(Request() with { Sources=sources },Rows(),"SENTIMENT_PUBLISHER_CONCENTRATION");
    }
    [Fact] public void Concentration_from_multiple_documents_abstains()
    {
        var rows=Rows();
        Blocked(Request(),rows.Append(rows[1] with { EventId="event_d",ContentSha256=DigestD }).ToArray(),
            "SENTIMENT_PUBLISHER_CONCENTRATION");
    }
    [Fact] public void Unknown_source_or_wrong_kind_is_not_admitted()
    {
        var rows=Rows(); rows[0]=rows[0] with { SourceId="unapproved" };
        Blocked(Request(),rows,"UNAUTHORIZED_SOURCE");
    }
    [Fact] public void Stale_source_and_model_mismatch_abstain()
    {
        var rows=Rows(); rows[0]=rows[0] with { ObservedUtc=AsOf.AddHours(-2) };
        Blocked(Request(),rows,"STALE_EVIDENCE");
        rows=Rows(); rows[1]=rows[1] with { ModelSha256=DigestA };
        Blocked(Request(),rows,"INVALID_MODEL_DECLARATION");
    }
    [Fact] public void Missing_reliability_criteria_and_uncertainty_abstain()
    {
        var rows=Rows(); rows[1]=rows[1] with { Reliability=Declared with { Independent=null } };
        Blocked(Request(),rows,"SOURCE_REVIEW_REQUIRED");
        rows=Rows(); rows[1]=rows[1] with { Uncertainty=.26m };
        Blocked(Request(),rows,"SENTIMENT_UNCERTAIN");
    }
    [Fact] public void Conflicting_event_identity_and_divergent_sentiment_abstain()
    {
        var rows=Rows();
        Blocked(Request(),rows.Append(rows[1] with { Value=.9m }).ToArray(),"CONFLICTING_EVENT");
        rows[1]=rows[1] with { Value=-.7m }; rows[2]=rows[2] with { Value=.7m };
        Blocked(Request(),rows,"SENTIMENT_DIVERGENCE");
    }
    [Fact] public void Missing_or_stale_macro_context_withholds_all_outputs()
    {
        Blocked(Request() with { MacroVintages=[] },Rows(),"MACRO_INCOMPLETE");
        var req=Request();
        var period=new DateOnly(2026,9,1);
        Blocked(req with { MacroRequirements=[new(Series,period,1)],
            MacroVintages=[new(Series,period,1,1m,AsOf.AddDays(-100),AsOf.AddDays(-99),DigestA)] },
            Rows(),"MACRO_STALE");
    }
    [Fact] public void Old_reference_period_does_not_become_fresh_when_published_recently()
    {
        var req=Request();
        var period=new DateOnly(2026,9,1);
        Blocked(req with { MacroRequirements=[new(Series,period,1)],
            MacroVintages=[new(Series,period,1,1m,AsOf.AddDays(-2),AsOf.AddDays(-1),DigestA)] },
            Rows(),"MACRO_STALE");
    }
    [Fact] public void Non_synthetic_or_ambiguous_source_scope_fails_closed()
    {
        Assert.Throws<ArgumentException>(()=>RacSyntheticMarketContext.Evaluate(Request() with { Mode="LIVE" },Rows()));
        Assert.Throws<ArgumentException>(()=>RacSyntheticMarketContext.Evaluate(Request() with { Sources=Sources.Append(Sources[0]).ToArray() },Rows()));
    }
}
