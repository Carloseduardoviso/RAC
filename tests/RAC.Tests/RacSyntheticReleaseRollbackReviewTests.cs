using System.Text.Json;
using RAC.Application;
using Review = RAC.Application.RacSyntheticReleaseRollbackReview;

namespace RAC.Tests;

public sealed class RacSyntheticReleaseRollbackReviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string BaselineCommit = new('a', 40);
    private static readonly string CandidateCommit = new('b', 40);
    private const string EnvironmentId = "synthetic-release-lab";
    private static readonly Review.ArtifactState Old = new(new('A', 64), new('B', 64));
    private static readonly Review.ArtifactState New = new(new('C', 64), new('D', 64));
    private static readonly Review.ArtifactState Unchanged = new(new('E', 64), new('F', 64));
    private static readonly Review.ComponentExpectation First = new("synthetic-api", Old, New);
    private static readonly Review.ComponentExpectation Second = new("synthetic-web", Unchanged, Unchanged);
    private static readonly Review.Request Request = new(EnvironmentId, BaselineCommit, CandidateCommit,
        Now.AddHours(-5), Now, TimeSpan.FromHours(6), [First, Second], true);

    private static Review.Observation Observe(Review.Phase phase, string commit, DateTimeOffset at,
        Review.ArtifactState api, char proof) => new(phase, EnvironmentId, commit, at, new string(proof, 64),
            [new(First.ComponentId, api, true), new(Second.ComponentId, Unchanged, true)]);

    private static readonly Review.Observation Before = Observe(Review.Phase.Baseline, BaselineCommit, Now.AddHours(-4), Old, '1');
    private static readonly Review.Observation Candidate = Observe(Review.Phase.Candidate, CandidateCommit, Now.AddHours(-3), New, '2');
    private static readonly Review.Observation Restored = Observe(Review.Phase.RestoredBaseline, BaselineCommit, Now.AddHours(-2), Old, '3');

    private static Review.Result Build(params Review.Observation[] observed) => Review.Evaluate(Request, observed);

    private static void AssertNoAuthority(Review.Result result)
    {
        Assert.False(result.ReleaseCommitVerified);
        Assert.False(result.ArtifactBytesVerified);
        Assert.False(result.IndependentEvidenceAuthenticated);
        Assert.False(result.RollbackRehearsed);
        Assert.False(result.HumanApprovalVerified);
        Assert.False(result.DeploymentAuthorized);
        Assert.False(result.ExecutionAuthorized);
    }

    private static void AssertBlocked(Review.Result result)
    {
        Assert.Equal("INCOMPLETE_SYNTHETIC_RELEASE_ROUND_TRIP", result.Status);
        Assert.Equal(2, result.ExpectedComponentCount);
        Assert.Equal(0, result.MatchingComponentCount);
        Assert.NotEmpty(result.Findings);
        AssertNoAuthority(result);
    }

    [Fact]
    public void ExactBaselineCandidateRestoredBaselineOnlyEstablishesDeclaredRoundTrip()
    {
        var result = Build(Restored, Before, Candidate);
        Assert.Equal("SYNTHETIC_RELEASE_ROUND_TRIP_ONLY", result.Status);
        Assert.Equal(2, result.ExpectedComponentCount);
        Assert.Equal(2, result.MatchingComponentCount);
        Assert.Empty(result.Findings);
        AssertNoAuthority(result);
        Assert.Equal(64, result.EvidenceSha256.Length);
    }

    [Fact]
    public void WrongArtifactOrConfigurationInAnyPhaseBlocksTheEntireRoundTrip()
    {
        foreach (var phase in new[] { Before, Candidate, Restored })
        {
            foreach (var state in new[] { phase.Components[0].State with { ArtifactSha256 = new('9', 64) },
                phase.Components[0].State with { ConfigurationSha256 = new('9', 64) } })
            {
                var changed = phase with { Components = [phase.Components[0] with { State = state }, phase.Components[1]] };
                AssertBlocked(Build(new[] { Before, Candidate, Restored }.Select(x => x.Phase == phase.Phase ? changed : x).ToArray()));
            }
        }
        AssertBlocked(Build(Before, Candidate, Restored with { Components = [new(First.ComponentId, New, true), Restored.Components[1]] }));
    }

    [Fact]
    public void MissingExtraDuplicateOrCaseAliasedComponentsCannotQualify()
    {
        AssertBlocked(Build(Before, Candidate, Restored with { Components = [Restored.Components[0]] }));
        AssertBlocked(Build(Before, Candidate, Restored with { Components = [.. Restored.Components, new("synthetic-extra", Old, true)] }));
        AssertBlocked(Build(Before, Candidate, Restored with { Components = [.. Restored.Components, Restored.Components[0]] }));
        Assert.Throws<ArgumentException>(() => Build(Before, Candidate,
            Restored with { Components = [Restored.Components[0] with { ComponentId = First.ComponentId.ToUpperInvariant() }, Restored.Components[1]] }));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedComponents = [First, First] }, [Before, Candidate, Restored]));
    }

    [Fact]
    public void EveryPhaseNeedsMatchingCommitEnvironmentAndHealthyComponents()
    {
        AssertBlocked(Build(Before, Candidate with { CommitSha = BaselineCommit }, Restored));
        AssertBlocked(Build(Before, Candidate, Restored with { EnvironmentId = "synthetic-other-lab" }));
        foreach (var phase in new[] { Before, Candidate, Restored })
        {
            var changed = phase with { Components = [phase.Components[0] with { Healthy = false }, phase.Components[1]] };
            AssertBlocked(Build(new[] { Before, Candidate, Restored }.Select(x => x.Phase == phase.Phase ? changed : x).ToArray()));
        }
    }

    [Fact]
    public void MissingDuplicatedPhaseOrEvidenceReuseCannotProveARoundTrip()
    {
        AssertBlocked(Build(Before, Restored));
        AssertBlocked(Build(Before, Before, Candidate));
        AssertBlocked(Build(Before, Candidate, Restored with { EvidenceSha256 = Before.EvidenceSha256 }));
    }

    [Fact]
    public void ChronologyMustBeStrictAndEvidenceCurrentAfterPredeclaration()
    {
        AssertBlocked(Build(Before with { ObservedUtc = Request.DeclaredUtc.AddSeconds(-1) }, Candidate, Restored));
        AssertBlocked(Build(Before, Candidate with { ObservedUtc = Before.ObservedUtc }, Restored));
        AssertBlocked(Build(Before, Candidate, Restored with { ObservedUtc = Candidate.ObservedUtc.AddSeconds(-1) }));
        AssertBlocked(Build(Before, Candidate, Restored with { ObservedUtc = Now.AddSeconds(1) }));
        AssertBlocked(Review.Evaluate(Request with { MaxEvidenceAge = TimeSpan.FromHours(3) }, [Before, Candidate, Restored]));
    }

    [Fact]
    public void NonSyntheticOrVacuousPlanAndMalformedMetadataAreRejected()
    {
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { SyntheticMode = false }, [Before, Candidate, Restored]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { EnvironmentId = "production" }, [Before, Candidate, Restored]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { CandidateCommitSha = BaselineCommit }, [Before, Candidate, Restored]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedComponents = [First with { Candidate = Old }, Second] }, [Before, Candidate, Restored]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { DeclaredUtc = Now.AddSeconds(1) }, [Before, Candidate, Restored]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { MaxEvidenceAge = TimeSpan.Zero }, [Before, Candidate, Restored]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { MaxEvidenceAge = TimeSpan.FromDays(8) }, [Before, Candidate, Restored]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedComponents = [] }, []));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedComponents = Enumerable.Repeat(First, 65).ToArray() }, []));
        Assert.Throws<ArgumentException>(() => Build(Before, Candidate, Restored, Restored));
        Assert.Throws<ArgumentException>(() => Build(Before, Candidate, Restored with { Components = Enumerable.Repeat(Restored.Components[0], 65).ToArray() }));
        Assert.Throws<ArgumentException>(() => Build(Before, Candidate, Restored with { EvidenceSha256 = "bad" }));
    }

    [Fact]
    public void CanonicalDigestBindsExactPhasePlanAndStatesWithoutDependingOnInputOrder()
    {
        var original = Build(Before, Candidate, Restored);
        var offset = TimeSpan.FromHours(-4);
        var reversed = new[] { Restored, Candidate, Before }.Select(x => x with
        {
            ObservedUtc = x.ObservedUtc.ToOffset(offset), Components = x.Components.Reverse().ToArray()
        }).ToArray();
        var permuted = Review.Evaluate(Request with { DeclaredUtc = Request.DeclaredUtc.ToOffset(offset),
            AsOfUtc = Now.ToOffset(offset), ExpectedComponents = [Second, First] }, reversed);
        Assert.Equal(original.EvidenceSha256, permuted.EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build(Before, Candidate, Restored with { EvidenceSha256 = new('4', 64) }).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Review.Evaluate(Request with { AsOfUtc = Now.AddMinutes(1) }, [Before, Candidate, Restored]).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build(Before, Candidate, Restored with {
            Components = [new(First.ComponentId, New, true), Restored.Components[1]] }).EvidenceSha256);
    }

    [Fact]
    public void ProjectionDoesNotLeakReleaseComponentEnvironmentOrArtifactIdentities()
    {
        foreach (var result in new[] { Build(Before, Candidate, Restored), Build(Before, Restored) })
        {
            var json = JsonSerializer.Serialize(result);
            foreach (var raw in new[] { BaselineCommit, CandidateCommit, EnvironmentId, First.ComponentId,
                Second.ComponentId, Old.ArtifactSha256, Old.ConfigurationSha256, Before.EvidenceSha256 })
                Assert.DoesNotContain(raw, json, StringComparison.Ordinal);
            AssertNoAuthority(result);
        }
    }
}
