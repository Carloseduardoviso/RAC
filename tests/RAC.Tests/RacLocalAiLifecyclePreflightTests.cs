using RAC.Application;
using static RAC.Application.RacLocalAiLifecyclePreflight;

namespace RAC.Tests;

public sealed class RacLocalAiLifecyclePreflightTests
{
    private static readonly DateTimeOffset Frozen = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Frozen.AddDays(1);
    private static readonly Guid Author = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Reviewer = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static string H(char ch) => new(ch,64);
    private static string Digest(int value)=>value.ToString("X64");
    private static ModelProfile Baseline => new(H('A'),H('B'),H('C'));
    private static ModelProfile Candidate => new(H('D'),H('E'),H('F'));
    private static Policy Rules => new(Author,Frozen,TimeSpan.FromDays(2),1000m,10m,2000m,1000000m);
    private static readonly string[] Checks = ["MODEL_PROVENANCE","LICENSE_COMPATIBILITY",
        "EGRESS_DENIED","PROMPT_INJECTION_ISOLATION","LOCAL_READY","SAFE_RECOVERY"];
    private static ModelEvidence Evidence(ModelProfile profile,int offset)
        => new(ProfileDigest(profile),0,Checks.Select((name,i)=>new ControlEvidence(name,
            Digest(offset+i),Now.AddHours(-1),true)).ToArray());
    private static RacWorkloadBenchmarkRun Run(ModelProfile profile, int run, int milliseconds)
    {
        var context = new RacWorkloadBenchmarkContext(H('1'),H('2'),H('3'),H('4'),1);
        return new(Guid.Parse($"00000000-0000-0000-0000-0000000001{run:D2}"),ProfileDigest(profile),context,
            Enumerable.Range(1,5).Select(i=>new RacWorkloadBenchmarkSample(
                Guid.Parse($"00000000-0000-0000-0000-0000000002{i:D2}"),Now.AddHours(-2),1,1,H('4'),
                TimeSpan.FromMilliseconds(milliseconds),TimeSpan.FromMilliseconds(milliseconds),1024L,null)).ToArray());
    }
    private static Bundle Fixture => new(Rules,Baseline,Candidate,Evidence(Baseline,100),Evidence(Candidate,200),
        Run(Baseline,1,500),Run(Candidate,2,520));
    private static void Unauthorized(Assessment a)
    {
        Assert.False(a.ActivationAuthorized);
        Assert.False(a.RollbackAuthorized);
        Assert.False(a.OperationallyVerified);
        Assert.False(a.IndependentReviewAuthenticated);
        Assert.False(a.ExternalFallbackAuthorized);
        Assert.False(a.TradingAuthorized);
    }
    [Fact]
    public void Complete_declared_pair_can_only_request_human_review()
    {
        var a=Assess(Fixture,Now,Phase.Proposal);
        Assert.Equal("HUMAN_REVIEW_REQUIRED",a.Status);
        Assert.True(a.DeclaredBaselineEligible);
        Assert.True(a.DeclaredCandidateEligible);
        Assert.Empty(a.Reasons);
        Assert.Matches("^[0-9A-F]{64}$",a.EvidenceSha256);
        Unauthorized(a);
    }
    [Fact]
    public void Review_is_bound_to_frozen_evidence_and_never_confers_authority()
    {
        var f=Fixture; var a=Assess(f,Now,Phase.Proposal);
        var review=new ReviewDeclaration(Reviewer,a.EvidenceSha256,Digest(500),Now.AddMinutes(-1),"APPROVE");
        var declared=Assess(f,Now,Phase.Proposal,review);
        Assert.Equal("DECLARED_REVIEW_AUTHENTICATION_REQUIRED",declared.Status);
        Assert.Equal(a.EvidenceSha256,declared.EvidenceSha256);
        Unauthorized(declared);
        foreach(var invalid in new[] {review with {ReviewerId=Author},review with {EvidenceSha256=H('0')},
            review with {ReviewedUtc=Frozen},review with {ReviewedUtc=Now.AddSeconds(1)},review with {ReviewArtifactSha256=a.EvidenceSha256}})
            Assert.Equal("REVIEW_DECLARATION_INVALID",Assess(f,Now,Phase.Proposal,invalid).Status);
        Assert.Equal("REVIEW_REJECTED",Assess(f,Now,Phase.Proposal,review with {Decision="REJECT"}).Status);
    }
    [Fact]
    public void Unavailable_candidate_only_proposes_rollback_if_baseline_has_current_evidence()
    {
        var f=Fixture;
        var invalid=f.CandidateEvidence with {Controls=f.CandidateEvidence.Controls.Select(c=>c with {Passed=c.Control!="LOCAL_READY"}).ToArray()};
        var failed=f with {CandidateEvidence=invalid};
        var proposal=Assess(failed,Now,Phase.Proposal);
        Assert.Equal("KEEP_BASELINE_REVIEW_REQUIRED",proposal.Status);
        var monitor=Assess(failed,Now,Phase.Monitoring);
        Assert.Equal("ROLLBACK_REVIEW_REQUIRED",monitor.Status);
        Assert.True(monitor.DeclaredBaselineEligible);
        Assert.False(monitor.DeclaredCandidateEligible);
        Assert.Contains("CANDIDATE_CONTROL_FAILED",monitor.Reasons);
        Unauthorized(monitor);
        var both=Assess(failed with {BaselineEvidence=f.BaselineEvidence with {ExternalTokens=null}},Now,Phase.Monitoring);
        Assert.Equal("DEGRADED_NO_ELIGIBLE_LOCAL_MODEL",both.Status);
        Unauthorized(both);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Incomplete_conflicting_stale_or_drifted_model_evidence_never_allows_candidate(int test)
    {
        var f=Fixture; var e=f.CandidateEvidence; var c=e.Controls.ToArray();
        e=test switch {
            0 => e with {Controls=c.Skip(1).ToArray()},
            1 => e with {Controls=c.Append(c[0]).ToArray()},
            2 => e with {Controls=c.Select(x=>x with {EvidenceSha256=c[0].EvidenceSha256}).ToArray()},
            3 => e with {Controls=c.Select(x=>x with {ObservedUtc=Frozen.AddSeconds(-1)}).ToArray()},
            4 => e with {Controls=c.Select(x=>x with {ObservedUtc=Now.AddSeconds(1)}).ToArray()},
            5 => e with {ProfileSha256=H('0')},
            6 => e with {ExternalTokens=1},
            _ => e with {Controls=c.Select(x=>x with {Passed=false}).ToArray()}
        };
        var a=Assess(f with {CandidateEvidence=e},Now,Phase.Proposal);
        Assert.Equal("KEEP_BASELINE_REVIEW_REQUIRED",a.Status);
        Assert.False(a.DeclaredCandidateEligible);
        Unauthorized(a);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Denies_regressed_uncomparable_misbound_or_unknown_resource_benchmarks(int test)
    {
        var f=Fixture;var c=f.CandidateBenchmark;
        c=test switch {
            0=>Run(Candidate,2,750), // relative regression below absolute ceiling
            1=>c with {ArtifactSha256=ProfileDigest(Baseline)},
            2=>c with {Context=c.Context with {WorkloadSha256=H('5')}},
            3=>c with {Samples=c.Samples.Select(s=>s with {Cpu=null}).ToArray()},
            4=>c with {Samples=c.Samples.Select(s=>s with {OutputSha256=H('5')}).ToArray()},
            _=>c with {Samples=c.Samples.Select(s=>s with {CompletedUtc=Frozen.AddSeconds(-1)}).ToArray()}
        };
        var a=Assess(f with {CandidateBenchmark=c},Now,Phase.Proposal);
        Assert.Equal("KEEP_BASELINE_REVIEW_REQUIRED",a.Status);
        Assert.False(a.DeclaredCandidateEligible);
        Unauthorized(a);
    }
    [Fact]
    public void Canonical_fingerprint_is_order_independent_and_binds_policy_profile_and_phase()
    {
        var f=Fixture;var a=Assess(f,Now,Phase.Proposal);
        var reordered=f with {CandidateEvidence=f.CandidateEvidence with {Controls=f.CandidateEvidence.Controls.Reverse().ToArray()},
            BaselineBenchmark=f.BaselineBenchmark with {Samples=f.BaselineBenchmark.Samples.Reverse().ToArray()}};
        Assert.Equal(a.EvidenceSha256,Assess(reordered,Now,Phase.Proposal).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Assess(f with {Policy=f.Policy with {MaxRegressionPercent=20m}},Now,Phase.Proposal).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Assess(f with {Candidate=f.Candidate with {ConfigurationSha256=H('9')}},Now,Phase.Proposal).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Assess(f,Now,Phase.Monitoring).EvidenceSha256);
    }
    [Fact]
    public void Reused_control_artifact_cannot_approve_distinct_profile()
    {
        var f=Fixture;
        var reused=f.CandidateEvidence with {Controls=f.CandidateEvidence.Controls.Select((c,i)=>
            c with {EvidenceSha256=f.BaselineEvidence.Controls[i].EvidenceSha256}).ToArray()};
        var a=Assess(f with {CandidateEvidence=reused},Now,Phase.Proposal);
        Assert.False(a.DeclaredCandidateEligible);
        Assert.Contains("CONTROL_EVIDENCE_REUSED",a.Reasons);
        Unauthorized(a);
    }
    [Fact]
    public void Missing_baseline_does_not_create_a_rollback_or_automatic_candidate()
    {
        var f=Fixture;
        var a=Assess(f with {BaselineEvidence=f.BaselineEvidence with {ExternalTokens=null}},Now,Phase.Monitoring);
        Assert.Equal("DEGRADED_REVIEW_REQUIRED",a.Status);
        Assert.False(a.DeclaredBaselineEligible);
        Assert.True(a.DeclaredCandidateEligible);
        Unauthorized(a);
    }
    [Fact]
    public void Review_can_be_reevaluated_later_but_cannot_extend_frozen_evidence_lifetime()
    {
        var f=Fixture;var a=Assess(f,Now,Phase.Proposal);
        var review=new ReviewDeclaration(Reviewer,a.EvidenceSha256,Digest(500),Now.AddMinutes(1),"APPROVE");
        var later=Assess(f,Now.AddMinutes(2),Phase.Proposal,review);
        Assert.Equal("DECLARED_REVIEW_AUTHENTICATION_REQUIRED",later.Status);
        Assert.Equal(a.EvidenceSha256,later.EvidenceSha256);
        var expired=Assess(f,Now.AddDays(3),Phase.Proposal,review);
        Assert.Equal("DEGRADED_NO_ELIGIBLE_LOCAL_MODEL",expired.Status);
        Unauthorized(expired);
    }
    [Fact]
    public void Invalid_policy_or_same_profiles_are_rejected()
    {
        var f=Fixture;
        Assert.Throws<ArgumentException>(()=>Assess(f with {Policy=f.Policy with {MaxEvidenceAge=TimeSpan.Zero}},Now,Phase.Proposal));
        Assert.Throws<ArgumentException>(()=>Assess(f with {Candidate=f.Baseline},Now,Phase.Proposal));
        Assert.Throws<ArgumentException>(()=>Assess(f,Now,(Phase)999));
    }
}