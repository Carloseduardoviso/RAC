using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Purely consultative local model lifecycle assessment. Supplied controls
/// and measurements are declarations, not verified telemetry, licensing, provenance,
/// egress enforcement, identity or authority. Never changes a runtime.</summary>
public static class RacLocalAiLifecyclePreflight
{
    private const int MaxControls = 16;
    private const int MaxSamples = 1000;
    private static readonly string[] RequiredControls =
        ["MODEL_PROVENANCE", "LICENSE_COMPATIBILITY", "EGRESS_DENIED",
            "PROMPT_INJECTION_ISOLATION", "LOCAL_READY", "SAFE_RECOVERY"];

    public enum Phase { Proposal, Monitoring }
    public sealed record ModelProfile(string ModelSha256, string RuntimeImageSha256, string ConfigurationSha256);
    public sealed record Policy(Guid AuthorId, DateTimeOffset FrozenUtc, TimeSpan MaxEvidenceAge,
        decimal MaxP95Milliseconds, decimal MaxRegressionPercent, decimal MaxCpuMillisecondsPerUnit,
        decimal MaxAllocatedBytesPerUnit);
    public sealed record ControlEvidence(string Control, string EvidenceSha256, DateTimeOffset ObservedUtc, bool Passed);
    public sealed record ModelEvidence(string ProfileSha256, int? ExternalTokens, IReadOnlyList<ControlEvidence> Controls);
    public sealed record Bundle(Policy Policy, ModelProfile Baseline, ModelProfile Candidate,
        ModelEvidence BaselineEvidence, ModelEvidence CandidateEvidence, RacWorkloadBenchmarkRun BaselineBenchmark,
        RacWorkloadBenchmarkRun CandidateBenchmark);
    public sealed record ReviewDeclaration(Guid ReviewerId, string EvidenceSha256, string ReviewArtifactSha256,
        DateTimeOffset ReviewedUtc, string Decision);

    public sealed record Assessment(string Status, bool DeclaredBaselineEligible, bool DeclaredCandidateEligible,
        IReadOnlyList<string> Reasons, string EvidenceSha256)
    {
        public bool ActivationAuthorized => false;
        public bool RollbackAuthorized => false;
        public bool OperationallyVerified => false;
        public bool IndependentReviewAuthenticated => false;
        public bool ExternalFallbackAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static string ProfileDigest(ModelProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!Digest(profile.ModelSha256) || !Digest(profile.RuntimeImageSha256) || !Digest(profile.ConfigurationSha256))
            throw new ArgumentException("Invalid local model profile.");
        return Hash(new { Schema = "RAC_LOCAL_AI_PROFILE_V1", profile });
    }

    public static Assessment Assess(Bundle bundle, DateTimeOffset asOfUtc, Phase phase,
        ReviewDeclaration? review = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var policy = bundle.Policy;
        if (policy is null || policy.AuthorId == Guid.Empty || asOfUtc == default ||
            policy.FrozenUtc == default || policy.FrozenUtc > asOfUtc ||
            policy.MaxEvidenceAge <= TimeSpan.Zero || policy.MaxEvidenceAge > TimeSpan.FromDays(30) ||
            policy.MaxP95Milliseconds is <= 0 or > 120000 ||
            policy.MaxRegressionPercent is < 0 or > 100 ||
            policy.MaxCpuMillisecondsPerUnit is <= 0 or > 100000000 ||
            policy.MaxAllocatedBytesPerUnit is <= 0 or > 1000000000000m ||
            phase is not (Phase.Proposal or Phase.Monitoring))
            throw new ArgumentException("Invalid local AI lifecycle boundary.");
        asOfUtc = asOfUtc.ToUniversalTime();
        policy = policy with { FrozenUtc = policy.FrozenUtc.ToUniversalTime() };
        var basePin = ProfileDigest(bundle.Baseline);
        var candidatePin = ProfileDigest(bundle.Candidate);
        if (basePin == candidatePin) throw new ArgumentException("Local model profiles must differ.");

        // Snapshot before comparison, fingerprint and eligibility. No raw data.
        var baseline = Snapshot(bundle.BaselineEvidence);
        var candidate = Snapshot(bundle.CandidateEvidence);
        var baselineRun = Snapshot(bundle.BaselineBenchmark);
        var candidateRun = Snapshot(bundle.CandidateBenchmark);
        var comparison = RacWorkloadEfficiencyAudit.Compare(baselineRun, candidateRun, asOfUtc, policy.MaxEvidenceAge);
        var evidenceSha256 = Hash(new
        {
            Schema = "RAC_LOCAL_AI_LIFECYCLE_V1", Phase = phase.ToString(),
            Policy = new { policy.AuthorId, policy.FrozenUtc, MaxEvidenceAgeTicks = policy.MaxEvidenceAge.Ticks,
                MaxP95 = Number(policy.MaxP95Milliseconds), Regression = Number(policy.MaxRegressionPercent),
                Cpu = Number(policy.MaxCpuMillisecondsPerUnit), Bytes = Number(policy.MaxAllocatedBytesPerUnit) },
            BaselinePin = basePin, CandidatePin = candidatePin,
            BaselineEvidence = Canonical(baseline), CandidateEvidence = Canonical(candidate),
            BaselineBenchmark = Canonical(baselineRun), CandidateBenchmark = Canonical(candidateRun)
        });

        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        bool b = CheckControls(baseline, basePin, policy, asOfUtc, "BASELINE", reasons)
            & CheckRun(baselineRun, basePin, policy, asOfUtc, "BASELINE", reasons);
        bool c = CheckControls(candidate, candidatePin, policy, asOfUtc, "CANDIDATE", reasons)
            & CheckRun(candidateRun, candidatePin, policy, asOfUtc, "CANDIDATE", reasons);
        if (baseline.Controls.Select(x => x.EvidenceSha256).Intersect(candidate.Controls.Select(x => x.EvidenceSha256),
                StringComparer.Ordinal).Any())
        {
            reasons.Add("CONTROL_EVIDENCE_REUSED");
            b = c = false;
        }
        if (!comparison.Comparable)
        {
            reasons.Add("COMPARABLE_PAIRED_BENCHMARK_REQUIRED");
            c = false;
        }
        else if (comparison.Candidate!.P95WallMilliseconds >
                 comparison.Baseline!.P95WallMilliseconds * (1m + policy.MaxRegressionPercent / 100m))
        {
            reasons.Add("CANDIDATE_P95_REGRESSION");
            c = false;
        }
        Assessment Result(string status) => new(status, b, c, Array.AsReadOnly(reasons.ToArray()), evidenceSha256);

        // No model automatically selected, started, activated or deployed.
        if (!b && !c) return Result("DEGRADED_NO_ELIGIBLE_LOCAL_MODEL");
        if (!b) return Result("DEGRADED_REVIEW_REQUIRED");
        if (!c) return Result(phase == Phase.Monitoring ? "ROLLBACK_REVIEW_REQUIRED" : "KEEP_BASELINE_REVIEW_REQUIRED");

        if (review is null)
            return Result(phase == Phase.Proposal ? "HUMAN_REVIEW_REQUIRED" : "CONTINUE_MONITORING_REVIEW_REQUIRED");

        var allControlHashes = baseline.Controls.Concat(candidate.Controls).Select(x => x.EvidenceSha256)
            .Append(basePin).Append(candidatePin).Append(evidenceSha256)
            .Append(bundle.Baseline.ModelSha256).Append(bundle.Candidate.ModelSha256)
            .Append(bundle.Baseline.RuntimeImageSha256).Append(bundle.Candidate.RuntimeImageSha256)
            .Append(bundle.Baseline.ConfigurationSha256).Append(bundle.Candidate.ConfigurationSha256);
        var latestEvidenceUtc = baseline.Controls.Concat(candidate.Controls).Select(x => x.ObservedUtc)
            .Concat(baselineRun.Samples.Concat(candidateRun.Samples).Select(x => x.CompletedUtc)).Max();
        if (review.ReviewerId == Guid.Empty || review.ReviewerId == policy.AuthorId ||
            review.EvidenceSha256 != evidenceSha256 || !Digest(review.ReviewArtifactSha256) ||
            allControlHashes.Contains(review.ReviewArtifactSha256, StringComparer.Ordinal) ||
            review.ReviewedUtc < latestEvidenceUtc || !Fresh(review.ReviewedUtc, policy, asOfUtc) ||
            review.Decision is not ("APPROVE" or "REJECT"))
        {
            reasons.Add("REVIEW_DECLARATION_INVALID");
            return Result("REVIEW_DECLARATION_INVALID");
        }
        if (review.Decision == "REJECT")
        {
            reasons.Add("REVIEW_REJECTED");
            return Result("REVIEW_REJECTED");
        }
        return Result("DECLARED_REVIEW_AUTHENTICATION_REQUIRED");
    }

    private static bool CheckControls(ModelEvidence evidence, string pin, Policy policy, DateTimeOffset now,
        string prefix, ISet<string> reasons)
    {
        bool ok = true;
        void Fail(string reason) { reasons.Add(prefix + "_" + reason); ok = false; }
        if (evidence.ProfileSha256 != pin) Fail("PROFILE_DRIFT");
        if (evidence.ExternalTokens != 0) Fail("ZERO_EXTERNAL_TOKENS_UNPROVEN");
        if (evidence.Controls.Count != RequiredControls.Length ||
            !evidence.Controls.Select(x => x.Control).ToHashSet(StringComparer.Ordinal).SetEquals(RequiredControls) ||
            evidence.Controls.Select(x => x.EvidenceSha256).Distinct(StringComparer.Ordinal).Count() != evidence.Controls.Count)
            Fail("CONTROL_COVERAGE_INVALID");
        if (evidence.Controls.Any(c => c.EvidenceSha256 == pin)) Fail("CONTROL_EVIDENCE_ALIAS");
        if (evidence.Controls.Any(c => !Fresh(c.ObservedUtc, policy, now))) Fail("CONTROL_STALE_OR_FUTURE");
        if (evidence.Controls.Any(c => !c.Passed)) Fail("CONTROL_FAILED");
        return ok;
    }

    private static bool CheckRun(RacWorkloadBenchmarkRun run, string pin, Policy policy, DateTimeOffset now,
        string prefix, ISet<string> reasons)
    {
        // Compare validates basic observations before this independent eligibility check.
        bool ok = true;
        void Fail(string reason) { reasons.Add(prefix + "_" + reason); ok = false; }
        if (run.ArtifactSha256 != pin) Fail("BENCHMARK_PROFILE_MISMATCH");
        if (run.Samples.Count < 5 || run.Samples.Select(s => s.PairId).Distinct().Count() != run.Samples.Count)
            Fail("BENCHMARK_COVERAGE_INVALID");
        if (run.Samples.Any(s => !Fresh(s.CompletedUtc, policy, now))) Fail("BENCHMARK_STALE_OR_FUTURE");
        if (run.Samples.Any(s => s.AttemptedUnits != run.Context.ExpectedUnits ||
                s.SucceededUnits != s.AttemptedUnits || s.OutputSha256 != run.Context.ExpectedOutputSha256))
            Fail("BENCHMARK_WORKLOAD_OR_OUTPUT_MISMATCH");
        if (run.Samples.Count != 0)
        {
            var milliseconds = run.Samples.Select(s => (decimal)s.Wall.Ticks / TimeSpan.TicksPerMillisecond).Order().ToArray();
            if (milliseconds[(int)decimal.Ceiling(milliseconds.Length * .95m) - 1] > policy.MaxP95Milliseconds)
                Fail("P95_LIMIT_EXCEEDED");
        }
        if (run.Samples.Any(s => !s.Cpu.HasValue || !s.AllocatedBytes.HasValue || s.SucceededUnits <= 0 ||
                (decimal)s.Cpu.Value.Ticks / TimeSpan.TicksPerMillisecond / s.SucceededUnits > policy.MaxCpuMillisecondsPerUnit ||
                (decimal)s.AllocatedBytes.Value / s.SucceededUnits > policy.MaxAllocatedBytesPerUnit))
            Fail("RESOURCE_LIMIT_OR_OBSERVATION_INVALID");
        return ok;
    }

    private static bool Fresh(DateTimeOffset observed, Policy policy, DateTimeOffset now) =>
        observed != default && observed >= policy.FrozenUtc && observed <= now && now - observed <= policy.MaxEvidenceAge;

    private static ModelEvidence Snapshot(ModelEvidence evidence)
    {
        if (evidence is null || !Digest(evidence.ProfileSha256) || evidence.ExternalTokens < 0 ||
            evidence.Controls is null || evidence.Controls.Count > MaxControls)
            throw new ArgumentException("Invalid local model evidence.");
        var controls = evidence.Controls.Take(MaxControls + 1).ToArray();
        if (controls.Length > MaxControls || controls.Any(c => c is null ||
                !RequiredControls.Contains(c.Control, StringComparer.Ordinal) || !Digest(c.EvidenceSha256) || c.ObservedUtc == default))
            throw new ArgumentException("Invalid local model control.");
        return evidence with { Controls = Array.AsReadOnly(controls.Select(c => c with
            { ObservedUtc = c.ObservedUtc.ToUniversalTime() }).ToArray()) };
    }

    private static RacWorkloadBenchmarkRun Snapshot(RacWorkloadBenchmarkRun run)
    {
        if (run is null || run.Samples is null || run.Samples.Count > MaxSamples)
            throw new ArgumentException("Invalid local model benchmark.");
        var samples = run.Samples.Take(MaxSamples + 1).ToArray();
        if (samples.Length > MaxSamples || samples.Any(s => s is null))
            throw new ArgumentException("Invalid local model benchmark sample.");
        return run with { Samples = Array.AsReadOnly(samples.Select(s => s with
            { CompletedUtc = s.CompletedUtc.ToUniversalTime() }).ToArray()) };
    }

    private static object Canonical(ModelEvidence evidence) => new
    {
        evidence.ProfileSha256, evidence.ExternalTokens,
        Controls = evidence.Controls.Select(c => JsonSerializer.Serialize(c)).Order(StringComparer.Ordinal).ToArray()
    };

    private static object Canonical(RacWorkloadBenchmarkRun run) => new
    {
        run.RunId, run.ArtifactSha256, run.Context,
        Samples = run.Samples.Select(s => JsonSerializer.Serialize(new
        {
            s.PairId, s.CompletedUtc, s.AttemptedUnits, s.SucceededUnits, s.OutputSha256, WallTicks = s.Wall.Ticks,
            CpuTicks = s.Cpu?.Ticks, s.AllocatedBytes, Joules = s.Joules.HasValue ? Number(s.Joules.Value) : null
        })).Order(StringComparer.Ordinal).ToArray()
    };
    private static string Number(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
    private static bool Digest(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
