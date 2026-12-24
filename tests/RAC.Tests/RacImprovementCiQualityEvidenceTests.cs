using RAC.Api;
using RAC.Domain;
using Evidence = RAC.Api.RacImprovementCiQualityEvidence;

namespace RAC.Tests;

public sealed class RacImprovementCiQualityEvidenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
    private static RacImprovementTransitionRequestRecord Request() => new()
    {
        Id = Guid.Parse("1ac8d561-f545-4e23-9001-ca544c671234"),
        ProposalId = "MEL-000001",
        ProposalDigest = new string('A', 64),
        FromStatus = "EM_EXECUCAO",
        ToStatus = "HOMOLOGADA",
        RequesterId = Guid.Parse("7e18bc41-e6a4-4230-a101-d3cb163a7123"),
        RequestedUtc = Now
    };

    private static Evidence.Binding Scope(RacImprovementTransitionRequestRecord request) =>
        new(request.Id, request.ProposalId, request.ProposalDigest, 42, 13, 90,
            new string('a', 40), new string('B', 64), "RAC.Api", "declared-analysis-1");

    private static Evidence.GitLabReceipt Ci(Evidence.Binding scope) => new(scope, Evidence.Outcome.Passed);
    private static Evidence.SonarReceipt Sonar(Evidence.Binding scope) =>
        new(scope, Evidence.AnalysisScope.MergeRequest, Evidence.Outcome.Passed,
            Evidence.Outcome.Passed, Evidence.Outcome.Passed);

    private static RacImprovementEvidencePreflight.Result Evaluate(
        RacImprovementTransitionRequestRecord request, Evidence.Binding? binding,
        Evidence.GitLabReceipt? ci, Evidence.SonarReceipt? sonar, string? digest = null) =>
        RacImprovementEvidencePreflight.Evaluate(request, [], [], digest ?? request.ProposalDigest,
            request.FromStatus, binding, ci, sonar);

    private static void Blocked(RacImprovementEvidencePreflight.Result result)
    {
        Assert.Equal("BLOCKED_ADVISORY_ONLY", result.State);
        Assert.False(result.OwnerAuthorizationVerified);
        Assert.False(result.IndependentEvidenceVerified);
        Assert.False(result.StatusTransitionAuthorized);
        Assert.False(result.FinancialAuthorization);
        Assert.False(result.HashMatchOnly);
    }

    [Fact]
    public void Matching_declarations_compose_with_existing_preflight_without_authority()
    {
        var request = Request();
        var scope = Scope(request);
        var existing = RacImprovementEvidencePreflight.Evaluate(request, [], [],
            request.ProposalDigest, request.FromStatus);
        var result = Evaluate(request, scope, Ci(scope), Sonar(scope));

        Assert.Equal(existing.Findings, result.Findings.Take(existing.Findings.Length));
        Assert.Contains(result.Findings, x => x.Code == "CI_QUALITY_DECLARATIONS_MATCH_ONLY");
        Assert.Contains(result.Findings, x => x.Code == "CI_QUALITY_PROVIDER_UNVERIFIED");
        Assert.DoesNotContain(existing.Findings, x => x.Code.StartsWith("CI_", StringComparison.Ordinal));
        Blocked(result);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)]
    public void Either_receipt_drift_blocks_a_matching_packet(int field)
    {
        var request = Request();
        var scope = Scope(request);
        var drift = field switch
        {
            0 => scope with { RequestId = Guid.NewGuid() },
            1 => scope with { ProposalId = "MEL-000002" },
            2 => scope with { ProposalDigest = new string('C', 64) },
            3 => scope with { GitLabProjectId = 43 },
            4 => scope with { MergeRequestIid = 14 },
            5 => scope with { PipelineId = 91 },
            6 => scope with { CommitSha = new string('b', 40) },
            7 => scope with { PipelineArtifactSha256 = new string('C', 64) },
            8 => scope with { SonarProjectKey = "RAC.Web" },
            9 => scope with { SonarAnalysisId = "other-analysis" },
            _ => throw new InvalidOperationException()
        };
        foreach (var result in new[]
        {
            Evaluate(request, scope, Ci(drift), Sonar(scope)),
            Evaluate(request, scope, Ci(scope), Sonar(drift))
        })
        {
            Assert.Contains(result.Findings, x => x.Code is "CI_DECLARATION_SCOPE_MISMATCH" or "SONAR_DECLARATION_SCOPE_MISMATCH");
            Assert.DoesNotContain(result.Findings, x => x.Code == "CI_QUALITY_DECLARATIONS_MATCH_ONLY");
            Blocked(result);
        }
    }

    [Theory]
    [InlineData(Evidence.AnalysisScope.Project)]
    [InlineData(Evidence.AnalysisScope.Branch)]
    [InlineData(Evidence.AnalysisScope.Unknown)]
    [InlineData((Evidence.AnalysisScope)99)]
    public void General_or_unknown_analysis_never_substitutes_merge_request(Evidence.AnalysisScope kind)
    {
        var request = Request();
        var scope = Scope(request);
        var result = Evaluate(request, scope, Ci(scope), Sonar(scope) with { Scope = kind });
        Assert.Contains(result.Findings, x => x.Code == "SONAR_MR_SCOPE_REQUIRED");
        Assert.DoesNotContain(result.Findings, x => x.Code == "CI_QUALITY_DECLARATIONS_MATCH_ONLY");
        Blocked(result);
    }

    [Theory]
    [InlineData(Evidence.Outcome.Failed)] [InlineData(Evidence.Outcome.Pending)]
    [InlineData(Evidence.Outcome.Unknown)] [InlineData(Evidence.Outcome.Skipped)]
    [InlineData((Evidence.Outcome)99)]
    public void Every_declared_pipeline_and_quality_condition_must_pass(Evidence.Outcome outcome)
    {
        var request = Request();
        var scope = Scope(request);
        var ci = Ci(scope);
        var sonar = Sonar(scope);
        foreach (var (result, code) in new[]
        {
            (Evaluate(request, scope, ci with { Pipeline = outcome }, sonar), "CI_PIPELINE_NOT_PASSED"),
            (Evaluate(request, scope, ci, sonar with { QualityGate = outcome }), "SONAR_QUALITY_NOT_PASSED"),
            (Evaluate(request, scope, ci, sonar with { Security = outcome }), "SONAR_SECURITY_NOT_PASSED"),
            (Evaluate(request, scope, ci, sonar with { Coverage = outcome }), "SONAR_COVERAGE_NOT_PASSED")
        })
        {
            Assert.Contains(result.Findings, x => x.Code == code);
            Assert.DoesNotContain(result.Findings, x => x.Code == "CI_QUALITY_DECLARATIONS_MATCH_ONLY");
            Blocked(result);
        }
    }

    [Fact]
    public void Missing_scope_or_receipts_and_stale_proposal_cannot_match()
    {
        var request = Request();
        var scope = Scope(request);
        var missingScope = Evaluate(request, null, Ci(scope), Sonar(scope));
        Assert.Contains(missingScope.Findings, x => x.Code == "CI_QUALITY_BINDING_INVALID");
        var missingReceipts = Evaluate(request, scope, null, null);
        Assert.Contains(missingReceipts.Findings, x => x.Code == "CI_DECLARATION_MISSING");
        Assert.Contains(missingReceipts.Findings, x => x.Code == "SONAR_DECLARATION_MISSING");
        var wrongRequest = scope with { RequestId = Guid.NewGuid() };
        var mismatched = Evaluate(request, wrongRequest, Ci(wrongRequest), Sonar(wrongRequest));
        Assert.Contains(mismatched.Findings, x => x.Code == "CI_QUALITY_BINDING_INVALID");
        var stale = Evaluate(request, scope, Ci(scope), Sonar(scope), new string('C', 64));
        Assert.Contains(stale.Findings, x => x.Code == "STALE_REQUEST");
        foreach (var result in new[] { missingScope, missingReceipts, mismatched, stale })
        {
            Assert.DoesNotContain(result.Findings, x => x.Code == "CI_QUALITY_DECLARATIONS_MATCH_ONLY");
            Blocked(result);
        }
    }

    [Fact]
    public void Malformed_or_unbounded_scope_is_rejected_even_when_receipts_repeat_it()
    {
        var request = Request();
        var good = Scope(request);
        foreach (var scope in new[]
        {
            good with { CommitSha = new string('A',40) },
            good with { CommitSha = new string('0',40) },
            good with { PipelineArtifactSha256 = new string('0',64) },
            good with { GitLabProjectId = 0 },
            good with { MergeRequestIid = -1 },
            good with { PipelineId = 0 },
            good with { SonarProjectKey = "https://untrusted.invalid/repo" },
            good with { SonarProjectKey = new string('x',129) },
            good with { SonarAnalysisId = "with whitespace" },
            good with { SonarAnalysisId = null! },
            good with { ProposalDigest = "invalid" }
        })
        {
            var result = Evaluate(request, scope, Ci(scope), Sonar(scope));
            Assert.Contains(result.Findings, x => x.Code == "CI_QUALITY_BINDING_INVALID");
            Assert.DoesNotContain(result.Findings, x => x.Code == "CI_QUALITY_DECLARATIONS_MATCH_ONLY");
            Assert.DoesNotContain(result.Findings, x => x.Description.Contains("untrusted.invalid", StringComparison.Ordinal));
            Blocked(result);
        }
    }
}