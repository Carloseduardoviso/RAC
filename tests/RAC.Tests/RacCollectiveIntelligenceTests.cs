using RAC.Application;

namespace RAC.Tests;

public sealed class RacCollectiveIntelligenceTests
{
    private static readonly DateTimeOffset Now=DateTimeOffset.Parse("2026-12-22T12:00:00Z");
    private static RacCollectiveIntelligence.Observation Row(string dept,string source,char digest,string stance="SUPPORT",
        string claim="claim-a",DateTimeOffset? observed=null,bool integrity=true) =>
        new(claim,dept,source,new string(digest,64),observed??Now.AddMinutes(-5),stance,
            new RacCollectiveEvidenceClassification.Observation(true,integrity,false,false,false));

    [Fact]
    public void Replicated_sources_never_multiply_support()
    {
        var result=RacCollectiveIntelligence.Evaluate("claim-a",
            [Row("research","source-a",'A'),Row("risk","source-alias",'A'),Row("research","source-a",'A')],Now,TimeSpan.FromHours(1));
        Assert.Equal("ABSTAIN",result.State);
        Assert.Equal(1,result.DistinctSourceGroups);
        Assert.Contains("INSUFFICIENT_SOURCE_GROUPS",result.Reasons);
        Assert.False(result.IndependentEvidenceVerified);
        Assert.False(result.SharingAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Transitive_aliases_cannot_fabricate_source_groups()
    {
        var result=RacCollectiveIntelligence.Evaluate("claim-a",
            [Row("research","source-a",'A'),Row("risk","source-b",'A'),Row("audit","source-b",'B')],Now,TimeSpan.FromHours(1));
        Assert.Equal(1,result.DistinctSourceGroups);
        Assert.Equal("ABSTAIN",result.State);
        Assert.Contains("INSUFFICIENT_SOURCE_GROUPS",result.Reasons);
    }

    [Fact]
    public void Divergence_is_preserved_even_inside_a_replicated_source()
    {
        var result=RacCollectiveIntelligence.Evaluate("claim-a",
            [Row("research","source-a",'A'),Row("risk","source-alias",'A',"OPPOSE"),Row("audit","source-b",'B')],Now,TimeSpan.FromHours(1));
        Assert.Equal("ABSTAIN",result.State);
        Assert.Equal(1,result.DivergentSourceGroups);
        Assert.Contains("DIVERGENT_OPINIONS",result.Reasons);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Aligned_distinct_sources_remain_declared_only_and_order_independent()
    {
        RacCollectiveIntelligence.Observation[] observations=[Row("research","source-a",'A'),Row("risk","source-b",'B')];
        var a=RacCollectiveIntelligence.Evaluate("claim-a",observations,Now,TimeSpan.FromHours(1));
        var b=RacCollectiveIntelligence.Evaluate("claim-a",observations.Reverse().ToArray(),Now,TimeSpan.FromHours(1));
        Assert.Equal("DECLARED_ALIGNMENT_ONLY",a.State);
        Assert.Equal(2,a.DistinctSourceGroups);
        Assert.Equal(2,a.DeclaredDepartments);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.False(a.IndependentEvidenceVerified);
        Assert.False(a.SharingAuthorized);
        Assert.False(a.TradingAuthorized);
    }

    [Fact]
    public void Distinct_sources_from_one_department_are_not_cross_department_review()
    {
        var result=RacCollectiveIntelligence.Evaluate("claim-a",
            [Row("research","source-a",'A'),Row("research","source-b",'B')],Now,TimeSpan.FromHours(1));
        Assert.Equal("ABSTAIN",result.State);
        Assert.Contains("INSUFFICIENT_DEPARTMENTS",result.Reasons);
    }

    [Fact]
    public void Stale_future_unverified_and_unrelated_evidence_fail_closed()
    {
        var result=RacCollectiveIntelligence.Evaluate("claim-a",
            [Row("research","source-a",'A',observed:Now.AddHours(-2)),Row("risk","source-b",'B',observed:Now.AddSeconds(1)),
             Row("audit","source-c",'C',integrity:false),Row("audit","source-d",'D',claim:"claim-b")],Now,TimeSpan.FromHours(1));
        Assert.Equal("ABSTAIN",result.State);
        Assert.Contains("STALE_OR_FUTURE_EVIDENCE",result.Reasons);
        Assert.Contains("INTEGRITY_NOT_REPORTED",result.Reasons);
        Assert.Contains("CLAIM_MISMATCH",result.Reasons);
        Assert.False(result.SharingAuthorized);
    }

    [Fact]
    public void Unknown_or_uncertain_evidence_never_supports_alignment()
    {
        var result=RacCollectiveIntelligence.Evaluate("claim-a",
            [Row("research","source-a",'A'),Row("risk","source-b",'B',"UNCERTAIN")],Now,TimeSpan.FromHours(1));
        Assert.Equal("ABSTAIN",result.State);
        Assert.Contains("UNCERTAIN_OPINIONS",result.Reasons);
        var invalid=RacCollectiveIntelligence.Evaluate("claim-a",
            [Row("research","source-a",'G')],Now,TimeSpan.FromHours(1));
        Assert.Contains("INVALID_OBSERVATION",invalid.Reasons);
    }
}
