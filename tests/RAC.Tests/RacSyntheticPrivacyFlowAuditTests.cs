using System.Text.Json;
using RAC.Application;
using Audit = RAC.Application.RacSyntheticPrivacyFlowAudit;

namespace RAC.Tests;

public sealed class RacSyntheticPrivacyFlowAuditTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Policy = new('A', 64);
    private static readonly Audit.Request Request = new(Now, Now.AddDays(-10), TimeSpan.FromDays(7), Policy, true);
    private static readonly Audit.Binding First = new("synthetic-flow-a", "synthetic-field-1",
        Audit.Classification.Metadata, Audit.Purpose.Diagnostics, Audit.Destination.IsolatedMemory, 1);
    private static readonly Audit.Binding Second = new("synthetic-flow-a", "synthetic-field-2",
        Audit.Classification.PseudonymousIdentifier, Audit.Purpose.Audit, Audit.Destination.IsolatedStore, 7);
    private static readonly Audit.Binding Third = new("synthetic-flow-b", "synthetic-field-1",
        Audit.Classification.Metadata, Audit.Purpose.Recovery, Audit.Destination.IsolatedStore, 30);
    private static readonly Audit.Binding[] Rules = [First, Second, Third];

    private static Audit.Observation Observe(Audit.Binding binding, char proof) =>
        new(binding.FlowId, binding.FieldId, binding.DataClass, binding.DeclaredPurpose, binding.DeclaredDestination,
            binding.RetentionDays, Policy, new string(proof, 64), Now.AddDays(-1));

    private static readonly Audit.Observation[] Observations = [Observe(First, '1'), Observe(Second, '2'), Observe(Third, '3')];
    private static Audit.Result Build(params Audit.Observation[] observations) => Audit.Build(Request, Rules, observations);

    private static void AssertNoAuthority(Audit.Result result)
    {
        Assert.False(result.ComplianceVerified);
        Assert.False(result.ConsentVerified);
        Assert.False(result.AccessAuthorized);
        Assert.False(result.DeletionAuthorized);
        Assert.False(result.RetentionPolicyAuthorized);
        Assert.False(result.IndependentEvidenceAuthenticated);
    }

    private static void AssertIncomplete(Audit.Result result, int matches)
    {
        Assert.Equal("INCOMPLETE_SYNTHETIC_PRIVACY_FLOW", result.Status);
        Assert.Equal(3, result.ExpectedBindingCount);
        Assert.Equal(matches, result.MatchingBindingCount);
        Assert.Equal(3 - matches, result.UnmatchedBindingCount);
        AssertNoAuthority(result);
    }

    [Fact]
    public void CompleteExactCategoricalBindingsProvideOnlySyntheticDocumentaryCoverage()
    {
        var result = Build(Observations[2], Observations[0], Observations[1]);
        Assert.Equal("SYNTHETIC_PRIVACY_FLOW_COVERAGE_ONLY", result.Status);
        Assert.Equal(3, result.ExpectedBindingCount);
        Assert.Equal(3, result.MatchingBindingCount);
        Assert.Equal(0, result.UnmatchedBindingCount);
        Assert.Equal(0, result.UnexpectedObservationCount);
        Assert.Empty(result.Findings);
        AssertNoAuthority(result);
    }

    [Fact]
    public void MissingOrUnexpectedObservationNeverShrinksExpectedScopeOrQualifiesEntireInventory()
    {
        var missing = Build(Observations[0], Observations[2]);
        AssertIncomplete(missing, 2);
        Assert.Contains("MISSING_OBSERVATION", missing.Findings);
        var extra = Observe(First with { FieldId = "synthetic-field-extra" }, '4');
        var overscope = Build(Observations.Append(extra).ToArray());
        AssertIncomplete(overscope, 3);
        Assert.Equal(1, overscope.UnexpectedObservationCount);
        Assert.Contains("UNEXPECTED_OBSERVATION", overscope.Findings);
    }

    [Fact]
    public void ClassificationPurposeDestinationAndRetentionMustMatchExactPredeclaredBinding()
    {
        foreach (var changed in new[] { Observations[0] with { DataClass = Audit.Classification.Restricted },
            Observations[0] with { DeclaredPurpose = Audit.Purpose.Recovery },
            Observations[0] with { DeclaredDestination = Audit.Destination.IsolatedStore },
            Observations[0] with { RetentionDays = 2 }, Observations[0] with { RetentionDays = 0 } })
        {
            var result = Build(Observations.Skip(1).Append(changed).ToArray());
            AssertIncomplete(result, 2);
            Assert.Contains("DECLARED_BINDING_MISMATCH", result.Findings);
        }
    }

    [Fact]
    public void StaleFutureOrPrePolicyEvidenceDoesNotEstablishCoverage()
    {
        foreach (var changed in new[] { Observations[0] with { ObservedUtc = Now.AddDays(-8) },
            Observations[0] with { ObservedUtc = Now.AddSeconds(1) },
            Observations[0] with { ObservedUtc = Request.PolicyDeclaredUtc.AddSeconds(-1) } })
        {
            var result = Build(Observations.Skip(1).Append(changed).ToArray());
            AssertIncomplete(result, 2);
            Assert.Contains("OBSERVATION_TIME_INVALID_OR_STALE", result.Findings);
        }
        var wrongPolicy = Build(Observations.Skip(1).Append(Observations[0] with { PolicySha256 = new('B', 64) }).ToArray());
        AssertIncomplete(wrongPolicy, 2);
        Assert.Contains("POLICY_BINDING_MISMATCH", wrongPolicy.Findings);
    }

    [Fact]
    public void DuplicateDeclarationsAreInvalidAndDuplicateObservationsCannotBeSelected()
    {
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Rules.Append(First).ToArray(), Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Rules.Append(First with { RetentionDays = 2 }).ToArray(), Observations));
        foreach (var duplicate in new[] { Observations[0], Observations[0] with { RetentionDays = 2 } })
        {
            var result = Build(Observations.Append(duplicate).ToArray());
            AssertIncomplete(result, 2);
            Assert.Contains("AMBIGUOUS_OBSERVATION", result.Findings);
        }
    }

    [Fact]
    public void SameFieldNameInAnotherFlowCannotSubstituteOrReuseEvidence()
    {
        var borrowed = Observations[2] with { SourceEvidenceSha256 = Observations[0].SourceEvidenceSha256 };
        var result = Build(Observations[0], Observations[1], borrowed);
        AssertIncomplete(result, 1);
        Assert.Contains("REUSED_OBSERVATION_EVIDENCE", result.Findings);
        var moved = Observations[2] with { FlowId = "synthetic-flow-other" };
        AssertIncomplete(Build(Observations[0], Observations[1], moved), 2);
    }

    [Fact]
    public void DigestCanonicalizesOrderAndUtcOffsetsAndBindsPolicyScopeAndObservations()
    {
        var original = Build(Observations);
        Assert.Equal(64, original.EvidenceSha256.Length);
        var offset = TimeSpan.FromHours(-4);
        var permuted = Audit.Build(Request with { AsOfUtc = Now.ToOffset(offset), PolicyDeclaredUtc = Request.PolicyDeclaredUtc.ToOffset(offset) },
            Rules.Reverse().ToArray(), Observations.Reverse().Select(x => x with { ObservedUtc = x.ObservedUtc.ToOffset(offset) }).ToArray());
        Assert.Equal(original.EvidenceSha256, permuted.EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build(Observations.Skip(1).Append(Observations[0] with { RetentionDays = 2 }).ToArray()).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Audit.Build(Request with { AsOfUtc = Now.AddMinutes(1) }, Rules, Observations).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Audit.Build(Request, Rules.Skip(1).Append(First with { RetentionDays = 2 }).ToArray(), Observations).EvidenceSha256);
    }

    [Fact]
    public void RejectsNonSyntheticMalformedCategoricalScopeAndUnboundedDimensions()
    {
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { SyntheticMode = false }, Rules, Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { PolicyDeclaredUtc = Now.AddSeconds(1) }, Rules, Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { MaxEvidenceAge = TimeSpan.Zero }, Rules, Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { MaxEvidenceAge = TimeSpan.FromDays(31) }, Rules, Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { PolicySha256 = "bad" }, Rules, Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, [], []));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Rules.Append(First with { FieldId = "synthetic-field-1".ToUpperInvariant() }).ToArray(), Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Rules.Append(First with { FlowId = "real-flow" }).ToArray(), Observations));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Rules.Append(First with { DataClass = (Audit.Classification)99 }).ToArray(), Observations));
        Assert.Throws<ArgumentException>(() => Build(Observations.Skip(1).Append(Observations[0] with { SourceEvidenceSha256 = "bad" }).ToArray()));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Enumerable.Repeat(First, 1001).ToArray(), []));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Rules, Enumerable.Repeat(Observations[0], 1001).ToArray()));
    }

    [Fact]
    public void ProjectionNeverMaterializesIdentifiersPathsContentOrAuthorization()
    {
        foreach (var result in new[] { Build(Observations), Build(Observations[0]) })
        {
            var json = JsonSerializer.Serialize(result);
            foreach (var raw in new[] { First.FlowId, First.FieldId, Second.FieldId, Third.FlowId, Policy, Observations[0].SourceEvidenceSha256 })
                Assert.DoesNotContain(raw, json, StringComparison.Ordinal);
            AssertNoAuthority(result);
        }
    }
}
