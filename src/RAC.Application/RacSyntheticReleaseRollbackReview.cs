using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Pure consistency review of a fictional release round-trip declaration.
/// It never reads Git or artifact bytes, invokes CI, deploys, rolls back,
/// authenticates evidence or establishes that a rehearsal actually occurred.
/// </summary>
public static class RacSyntheticReleaseRollbackReview
{
    private const int MaxComponents = 64;
    private const int MaxPhases = 3;

    public enum Phase { Baseline = 1, Candidate = 2, RestoredBaseline = 3 }
    public sealed record ArtifactState(string ArtifactSha256, string ConfigurationSha256);
    public sealed record ComponentExpectation(string ComponentId, ArtifactState Baseline, ArtifactState Candidate);
    public sealed record ComponentObservation(string ComponentId, ArtifactState State, bool Healthy);
    public sealed record Request(string EnvironmentId, string BaselineCommitSha, string CandidateCommitSha,
        DateTimeOffset DeclaredUtc, DateTimeOffset AsOfUtc, TimeSpan MaxEvidenceAge,
        IReadOnlyList<ComponentExpectation> ExpectedComponents, bool SyntheticMode);
    public sealed record Observation(Phase Phase, string EnvironmentId, string CommitSha,
        DateTimeOffset ObservedUtc, string EvidenceSha256, IReadOnlyList<ComponentObservation> Components);
    public sealed record Result(string Status, int ExpectedComponentCount, int MatchingComponentCount,
        IReadOnlyList<string> Findings, string EvidenceSha256)
    {
        public bool ReleaseCommitVerified => false;
        public bool ArtifactBytesVerified => false;
        public bool IndependentEvidenceAuthenticated => false;
        public bool RollbackRehearsed => false;
        public bool HumanApprovalVerified => false;
        public bool DeploymentAuthorized => false;
        public bool ExecutionAuthorized => false;
    }

    public static Result Evaluate(Request request, IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observations);
        if (request.ExpectedComponents is null)
            throw new ArgumentException("Missing fictional component roster.");
        var expected = Snapshot(request.ExpectedComponents, 1, MaxComponents);
        var supplied = Snapshot(observations, 0, MaxPhases);
        var asOf = request.AsOfUtc.ToUniversalTime();
        var declared = request.DeclaredUtc.ToUniversalTime();
        if (!request.SyntheticMode || !FictionalId(request.EnvironmentId) ||
            !Commit(request.BaselineCommitSha) || !Commit(request.CandidateCommitSha) ||
            request.BaselineCommitSha == request.CandidateCommitSha || asOf == default ||
            declared == default || declared >= asOf || request.MaxEvidenceAge <= TimeSpan.Zero ||
            request.MaxEvidenceAge > TimeSpan.FromDays(7) ||
            expected.Any(x => x is null || !FictionalId(x.ComponentId) || !ValidState(x.Baseline) ||
                !ValidState(x.Candidate)) ||
            expected.Select(x => x.ComponentId).Distinct(StringComparer.Ordinal).Count() != expected.Length ||
            expected.All(x => x.Baseline == x.Candidate))
            throw new ArgumentException("Invalid or vacuous fictional round-trip scope.");

        var canonical = new List<Observation>(supplied.Length);
        foreach (var observation in supplied)
        {
            if (observation is null || observation.Components is null || !Enum.IsDefined(observation.Phase) ||
                !FictionalId(observation.EnvironmentId) || !Commit(observation.CommitSha) ||
                !Digest(observation.EvidenceSha256))
                throw new ArgumentException("Invalid fictional phase metadata.");
            var components = Snapshot(observation.Components, 0, MaxComponents);
            if (components.Any(x => x is null || !FictionalId(x.ComponentId) || !ValidState(x.State)))
                throw new ArgumentException("Invalid fictional component metadata.");
            canonical.Add(observation with
            {
                ObservedUtc = observation.ObservedUtc.ToUniversalTime(),
                Components = Array.AsReadOnly(components.OrderBy(x => x.ComponentId, StringComparer.Ordinal)
                    .ThenBy(x => x.State.ArtifactSha256, StringComparer.Ordinal)
                    .ThenBy(x => x.State.ConfigurationSha256, StringComparer.Ordinal)
                    .ThenBy(x => x.Healthy).ToArray())
            });
        }

        expected = expected.OrderBy(x => x.ComponentId, StringComparer.Ordinal).ToArray();
        var ordered = canonical.OrderBy(x => x.Phase).ThenBy(x => x.ObservedUtc)
            .ThenBy(x => x.EnvironmentId, StringComparer.Ordinal).ThenBy(x => x.CommitSha, StringComparer.Ordinal)
            .ThenBy(x => x.EvidenceSha256, StringComparer.Ordinal)
            // All row content is bounded and categorical; tie-break even conflicting
            // duplicate observations without input-order-dependent fingerprints.
            .ThenBy(x => JsonSerializer.Serialize(x.Components), StringComparer.Ordinal).ToArray();
        var keys = expected.Select(x => x.ComponentId).ToHashSet(StringComparer.Ordinal);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var phases = ordered.ToLookup(x => x.Phase);
        if (ordered.Select(x => x.EvidenceSha256).Distinct(StringComparer.Ordinal).Count() != ordered.Length)
            findings.Add("REUSED_PHASE_EVIDENCE");

        foreach (var phase in Enum.GetValues<Phase>())
        {
            var matches = phases[phase].ToArray();
            if (matches.Length != 1)
            {
                findings.Add(matches.Length == 0 ? "MISSING_PHASE" : "AMBIGUOUS_PHASE");
                continue;
            }
            var observation = matches[0];
            var candidate = phase == Phase.Candidate;
            if (observation.EnvironmentId != request.EnvironmentId ||
                observation.CommitSha != (candidate ? request.CandidateCommitSha : request.BaselineCommitSha))
                findings.Add("PHASE_SCOPE_MISMATCH");
            if (observation.ObservedUtc == default || observation.ObservedUtc <= declared ||
                observation.ObservedUtc > asOf || asOf - observation.ObservedUtc > request.MaxEvidenceAge)
                findings.Add("PHASE_TIME_INVALID_OR_STALE");

            var byComponent = observation.Components.ToLookup(x => x.ComponentId, StringComparer.Ordinal);
            if (observation.Components.Any(x => !keys.Contains(x.ComponentId)))
                findings.Add("UNEXPECTED_COMPONENT");
            foreach (var item in expected)
            {
                var rows = byComponent[item.ComponentId].ToArray();
                if (rows.Length != 1)
                {
                    findings.Add(rows.Length == 0 ? "MISSING_COMPONENT" : "AMBIGUOUS_COMPONENT");
                    continue;
                }
                if (!rows[0].Healthy)
                    findings.Add("COMPONENT_HEALTH_NOT_DECLARED");
                if (rows[0].State != (candidate ? item.Candidate : item.Baseline))
                    findings.Add("COMPONENT_STATE_MISMATCH");
            }
        }

        if (ordered.Length == MaxPhases && Enum.GetValues<Phase>().All(p => phases[p].Count() == 1) &&
            !(phases[Phase.Baseline].Single().ObservedUtc < phases[Phase.Candidate].Single().ObservedUtc &&
                phases[Phase.Candidate].Single().ObservedUtc < phases[Phase.RestoredBaseline].Single().ObservedUtc))
            findings.Add("PHASE_CHRONOLOGY_INVALID");

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_RELEASE_ROUND_TRIP_V1", request.SyntheticMode, request.EnvironmentId,
            request.BaselineCommitSha, request.CandidateCommitSha, DeclaredUtc = declared, AsOfUtc = asOf,
            MaxEvidenceAgeTicks = request.MaxEvidenceAge.Ticks, ExpectedComponents = expected,
            Observations = ordered
        })));
        var complete = findings.Count == 0;
        return new(complete ? "SYNTHETIC_RELEASE_ROUND_TRIP_ONLY" : "INCOMPLETE_SYNTHETIC_RELEASE_ROUND_TRIP",
            expected.Length, complete ? expected.Length : 0, Array.AsReadOnly(findings.ToArray()), digest);
    }

    private static bool FictionalId(string? id) => id is { Length: > 10 and <= 80 } &&
        id.StartsWith("synthetic-", StringComparison.Ordinal) &&
        id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool Commit(string? value) => value is { Length: 40 } &&
        value.Any(c => c != '0') && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.Any(c => c != '0') && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool ValidState(ArtifactState? state) => state is not null &&
        Digest(state.ArtifactSha256) && Digest(state.ConfigurationSha256);

    private static T[] Snapshot<T>(IReadOnlyList<T> source, int min, int max)
    {
        var count = source.Count;
        if (count < min || count > max)
            throw new ArgumentException("Invalid fictional population dimensions.");
        var result = new T[count];
        try
        {
            for (var i = 0; i < count; i++)
                result[i] = source[i];
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Declared fictional population changed.");
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Declared fictional population changed.");
        }
        if (source.Count != count)
            throw new ArgumentException("Declared fictional population changed.");
        return result;
    }
}
