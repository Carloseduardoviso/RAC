using RAC.Application;
using static RAC.Application.RacGuardianCoveragePreflight;

namespace RAC.Tests;

public sealed class RacGuardianCoveragePreflightTests
{
    private static readonly DateTimeOffset Freeze = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Decision = Freeze.AddHours(1);
    private static readonly DateTimeOffset Capture = Decision.AddHours(1);
    private static readonly DateTimeOffset Now = Capture.AddHours(1);
    private static readonly Guid Author = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Producer = new("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Reviewer = new("10000000-0000-0000-0000-000000000003");
    private static readonly string[] Categories = ["DECISION", "ORDER", "DATA", "EXPERIMENT", "PERMISSION", "CONFLICT_COMPLIANCE"];
    private static string Hash(int n) => n.ToString("X64");

    private static Plan FrozenPlan() => new(Author, Freeze, TimeSpan.FromDays(1), .01m,
        Categories.Select((category, i) => new Expected($"ITEM-{i}", category, Producer, Decision)).ToArray());

    private static Evidence[] Batch() => Categories.Select((category, i) =>
        new Evidence($"ITEM-{i}", category, Producer, Decision.AddMinutes(-1), Capture,
            Hash(10+i), Hash(20+i), true, category == "EXPERIMENT" ? 3m : null,
            category == "EXPERIMENT" ? 3m : null)).ToArray();

    private static ReviewDeclaration Review(Plan plan, Evidence[] batch) =>
        new(Reviewer, BundleDigest(plan, batch), Hash(100), Now.AddMinutes(-1), true);

    [Fact]
    public void CompleteDeclaredCoverageRemainsAdvisoryOnly()
    {
        var p=FrozenPlan();var b=Batch();var result=Assess(p,b,Review(p,b),Now);
        Assert.Equal("DECLARED_COVERAGE_READY_FOR_HUMAN_REVIEW",result.Status);
        Assert.Equal(6,result.ExpectedCount);
        Assert.Equal(6,result.ObservedCount);
        Assert.False(result.OperationallyVerified);
        Assert.False(result.IndependentReviewAuthenticated);
        Assert.False(result.PopulationAuthenticated);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.PolicyChangeAuthorized);
        Assert.False(result.EnforcementAuthorized);
        Assert.False(result.ActivationAuthorized);
        Assert.False(result.PrivilegeChangeAuthorized);
    }

    [Fact]
    public void MissingCategoryOrDuplicatePlanInvalidatesFreeze()
    {
        var p=FrozenPlan();var b=Batch();
        Assert.Throws<ArgumentException>(() => BundleDigest(p with { Items=p.Items.Take(5).ToArray() },b));
        Assert.Throws<ArgumentException>(() => BundleDigest(p with { Items=p.Items.Append(p.Items[0]).ToArray() },b));
        Assert.Throws<ArgumentException>(() => BundleDigest(p with { FrozenUtc=Decision },b));
    }

    [Fact]
    public void MissingUnexpectedDuplicateAndReusedEvidenceFailClosed()
    {
        var p=FrozenPlan();var b=Batch();
        var missing=Assess(p,b.Take(5).ToArray(),null,Now);
        Assert.Equal("BLOCK_REVIEW",missing.Status);Assert.Contains("COVERAGE_MISMATCH",missing.Findings);
        var extra=Assess(p,b.Append(b[0] with { ItemId="ITEM-NEW" }).ToArray(),null,Now);
        Assert.Contains("COVERAGE_MISMATCH",extra.Findings);
        var duplicate=Assess(p,b.Append(b[0]).ToArray(),null,Now);
        Assert.Contains("DUPLICATE_EVIDENCE",duplicate.Findings);
        b[1]=b[1] with { EvidenceSha256=b[0].EvidenceSha256 };
        Assert.Contains("REUSED_EVIDENCE_DIGEST",Assess(p,b,null,Now).Findings);
    }

    [Fact]
    public void LeakageAndPrematureOrStaleCaptureRejected()
    {
        var p=FrozenPlan();var b=Batch();
        b[2]=b[2] with { InputAvailableUtc=Decision.AddSeconds(1) };
        Assert.Contains("TEMPORAL_LEAKAGE",Assess(p,b,null,Now).Findings);
        b=Batch();b[2]=b[2] with { CapturedUtc=Decision.AddSeconds(-1) };
        Assert.Contains("EVIDENCE_TIME_INVALID",Assess(p,b,null,Now).Findings);
        b=Batch();b[2]=b[2] with { CapturedUtc=Now.AddSeconds(1) };
        Assert.Contains("EVIDENCE_TIME_INVALID",Assess(p,b,null,Now).Findings);
        b=Batch();Assert.Contains("EVIDENCE_TIME_INVALID",Assess(p,b,null,Now.AddDays(2)).Findings);
    }

    [Fact]
    public void FailedCheckOrMetricDisagreementCannotBeApprovedAway()
    {
        var p=FrozenPlan();var b=Batch();b[4]=b[4] with { CheckPassed=false };
        Assert.Contains("CONTROL_FAILED",Assess(p,b,Review(p,b),Now).Findings);
        b=Batch();b[3]=b[3] with { DeclaredMetric=4m };
        Assert.Contains("METRIC_DISAGREEMENT",Assess(p,b,Review(p,b),Now).Findings);
        b=Batch();b[3]=b[3] with { RecomputedMetric=null };
        Assert.Contains("METRIC_UNAVAILABLE",Assess(p,b,Review(p,b),Now).Findings);
        b=Batch();b[0]=b[0] with { DeclaredMetric=0m, RecomputedMetric=0m };
        Assert.Contains("UNEXPECTED_METRIC",Assess(p,b,Review(p,b),Now).Findings);
    }

    [Fact]
    public void ReviewMustBeFreshIndependentAndBoundToExactBundle()
    {
        var p=FrozenPlan();var b=Batch();var r=Review(p,b);
        Assert.Equal("REVIEW_REQUIRED",Assess(p,b,null,Now).Status);
        Assert.Contains("REVIEW_INVALID",Assess(p,b,r with { ReviewerId=Author },Now).Findings);
        Assert.Contains("REVIEW_INVALID",Assess(p,b,r with { ReviewerId=Producer },Now).Findings);
        Assert.Contains("REVIEW_INVALID",Assess(p,b,r with { ReviewedUtc=Capture.AddSeconds(-1) },Now).Findings);
        Assert.Contains("REVIEW_INVALID",Assess(p,b,r with { ReviewedUtc=Now.AddSeconds(1) },Now).Findings);
        Assert.Contains("REVIEW_REJECTED",Assess(p,b,r with { Approved=false },Now).Findings);
        b[0]=b[0] with { SourceSha256=Hash(999) };
        Assert.Contains("REVIEW_INVALID",Assess(p,b,r,Now).Findings);
    }

    [Fact]
    public void BundleDigestIsCanonicalAndBindsFrozenPlanAndObservedEvidence()
    {
        var p=FrozenPlan();var b=Batch();var digest=BundleDigest(p,b);
        Assert.Equal(digest,BundleDigest(p with { Items=p.Items.Reverse().ToArray() },b.Reverse().ToArray()));
        Assert.NotEqual(digest,BundleDigest(p with { MetricTolerance=.02m },b));
        b[0]=b[0] with { SourceSha256=Hash(333) };
        Assert.NotEqual(digest,BundleDigest(p,b));
    }

    [Fact]
    public void RouteAndDigestShapeMustMatchFrozenIdentity()
    {
        var p=FrozenPlan();var b=Batch();
        b[0]=b[0] with { ProducerId=Reviewer };
        Assert.Contains("EVIDENCE_IDENTITY_MISMATCH",Assess(p,b,null,Now).Findings);
        b=Batch();b[0]=b[0] with { Category="ORDER" };
        Assert.Contains("EVIDENCE_IDENTITY_MISMATCH",Assess(p,b,null,Now).Findings);
        b=Batch();b[0]=b[0] with { EvidenceSha256="raw secret-like text" };
        Assert.Contains("EVIDENCE_SHAPE_INVALID",Assess(p,b,null,Now).Findings);
    }
}
