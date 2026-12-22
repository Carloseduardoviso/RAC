using RAC.Application;
using static RAC.Application.RacPromptClaimReview;

namespace RAC.Tests;

public sealed class RacPromptClaimReviewTests
{
    private static readonly DateTimeOffset Frozen=DateTimeOffset.Parse("2026-12-22T10:00:00Z");
    private static string D(char value)=>new(value,64);
    private static Manifest Plan()=>new("report-summary","v2",D('A'),"local-model",D('B'),"author",
        Frozen,Frozen.AddHours(1),[new("source-one",D('C'),Frozen.AddMinutes(-30)),
        new("source-two",D('D'),Frozen.AddMinutes(-10))]);
    private static Response Output(Manifest plan)=>new(CreateManifestHash(plan),D('E'),Frozen.AddMinutes(5),
        [new("claim-one",D('F')),new("claim-two",D('1'))]);
    private static ClaimReview[] Reviews(Manifest plan,Response response)=>
        [new("claim-one",D('F'),response.ManifestSha256,response.ResponseSha256,"reviewer-one",
            Frozen.AddMinutes(6),"SUPPORTED",[new("source-one",D('C'))]),
         new("claim-two",D('1'),response.ManifestSha256,response.ResponseSha256,"reviewer-two",
            Frozen.AddMinutes(7),"SUPPORTED",[new("source-two",D('D'))])];
    private static Assessment Evaluate(Manifest p,Response o,IReadOnlyList<ClaimReview> reviews)=>
        Assess(p,o,reviews,Frozen.AddMinutes(10));

    [Fact]
    public void All_declared_claims_supported_still_does_not_authenticate_truth_or_authorize()
    {
        var p=Plan();var o=Output(p);
        var a=Evaluate(p,o,Reviews(p,o));
        Assert.Equal("DECLARED_SUPPORT_COMPLETE",a.Status);
        Assert.Equal(2,a.DeclaredClaims);
        Assert.Equal(2,a.SupportedClaims);
        Assert.False(a.SemanticTruthVerified);
        Assert.False(a.CompleteResponseCoverageVerified);
        Assert.False(a.IndependentReviewVerified);
        Assert.False(a.ExecutionAuthorized);
        Assert.False(a.PromptActivationAuthorized);
        Assert.False(a.TradingAuthorized);
        Assert.NotNull(a.EvidenceSha256);
    }

    [Fact]
    public void Manifest_binds_prompt_version_model_source_digest_and_time()
    {
        var p=Plan();var hash=CreateManifestHash(p);
        Assert.Equal(hash,CreateManifestHash(p with{Sources=p.Sources.Reverse().ToArray()}));
        Assert.NotEqual(hash,CreateManifestHash(p with{PromptVersion="v3"}));
        Assert.NotEqual(hash,CreateManifestHash(p with{PromptSha256=D('9')}));
        Assert.NotEqual(hash,CreateManifestHash(p with{ModelSha256=D('9')}));
        Assert.NotEqual(hash,CreateManifestHash(p with{Sources=[p.Sources[0] with{SourceSha256=D('9')},p.Sources[1]]}));
        var o=Output(p);
        Assert.Equal("ABSTAIN",Evaluate(p with{PromptVersion="v3"},o,Reviews(p,o)).Status);
    }

    [Fact]
    public void Missing_duplicate_and_unknown_claim_reviews_abstain()
    {
        var p=Plan();var o=Output(p);var r=Reviews(p,o);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0],r[0]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0],r[1] with{ClaimId="invented"}]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o with{Claims=[o.Claims[0],o.Claims[0]]},r).Status);
    }

    [Fact]
    public void Citation_requires_frozen_source_and_exact_digest()
    {
        var p=Plan();var o=Output(p);var r=Reviews(p,o);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{Citations=[new("source-one",D('9'))]},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{Citations=[new("unknown",D('C'))]},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{Citations=[]},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{Citations=[new("source-one",D('C')),new("source-one",D('C'))]},r[1]]).Status);
    }

    [Fact]
    public void Contradiction_unsupported_and_uncertain_verdicts_abstain()
    {
        var p=Plan();var o=Output(p);var r=Reviews(p,o);
        foreach(var verdict in new[]{"CONTRADICTED","UNSUPPORTED","UNCERTAIN","UNKNOWN"})
        {
            var a=Evaluate(p,o,[r[0] with{Verdict=verdict},r[1]]);
            Assert.Equal("ABSTAIN",a.Status);
            Assert.False(a.PromptActivationAuthorized);
        }
    }

    [Fact]
    public void Reviews_must_bind_response_claim_and_manifest_without_self_review()
    {
        var p=Plan();var o=Output(p);var r=Reviews(p,o);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{ClaimSha256=D('9')},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{ResponseSha256=D('9')},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{ManifestSha256=D('9')},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{ReviewerId="author"},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{ReviewerId="local-model"},r[1]]).Status);
    }

    [Fact]
    public void Future_source_or_review_and_response_outside_window_are_rejected()
    {
        var p=Plan();var o=Output(p);var r=Reviews(p,o);
        Assert.Throws<ArgumentException>(()=>CreateManifestHash(p with{Sources=[p.Sources[0] with{AvailableUtc=Frozen.AddMinutes(1)}]}));
        Assert.Equal("ABSTAIN",Evaluate(p,o with{ProducedUtc=Frozen.AddSeconds(-1)},r).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o with{ProducedUtc=Frozen.AddHours(2)},r).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{ReviewedUtc=o.ProducedUtc.AddSeconds(-1)},r[1]]).Status);
        Assert.Equal("ABSTAIN",Evaluate(p,o,[r[0] with{ReviewedUtc=Frozen.AddMinutes(11)},r[1]]).Status);
    }

    [Fact]
    public void Evidence_hash_stable_on_reordering_and_changes_with_review_identity()
    {
        var p=Plan();var o=Output(p);var r=Reviews(p,o);var a=Evaluate(p,o,r);
        Assert.NotNull(a.EvidenceSha256);
        Assert.Equal(a.EvidenceSha256,Evaluate(p,o with{Claims=o.Claims.Reverse().ToArray()},r.Reverse().ToArray()).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Evaluate(p,o,[r[0] with{ReviewerId="another-reviewer"},r[1]]).EvidenceSha256);
    }
}