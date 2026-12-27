using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Documentary consistency of fictional challenges to a recomputed advisory
/// council result. Never resolves dissent, overrides veto, authenticates an
/// independent reviewer, approves a proposal or changes authority.
/// </summary>
public static class RacSyntheticContestationReview
{
    private const int MaximumDeclarations = 64;
    public enum Outcome { Documented = 1, Insufficient = 2 }

    public sealed record Scope(string ProposalSha256, string PolicySha256, string ManifestSha256,
        string DeliberationEvidenceSha256);
    public sealed record Request(RacParliamentDeliberation.Proposal Proposal, Scope ExpectedScope,
        string CurrentPolicySha256, DateTimeOffset DeliberationCutoffUtc, DateTimeOffset ReviewAsOfUtc,
        IReadOnlyList<RacParliamentDeliberation.Seat> Seats, IReadOnlyList<RacParliamentDeliberation.Vote> Votes,
        bool SyntheticMode);
    public sealed record Challenge(string ChallengerId, Scope Binding, string EvidenceSha256, DateTimeOffset SubmittedUtc);
    public sealed record Response(string ChallengerId, Scope Binding, string ChallengeEvidenceSha256,
        RacIndependentReviewerScreening.Declaration Reviewer, string EvidenceSha256, DateTimeOffset ReviewedUtc,
        Outcome Outcome);
    public sealed record Result(string Status, int DeclaredDissentCount, int DocumentedChallengeCount,
        bool RiskVetoDeclared, IReadOnlyList<string> Findings, string EvidenceSha256)
    {
        public bool IndependenceAuthenticated => false;
        public bool ProposalApproved => false;
        public bool ContestationResolved => false;
        public bool RiskOverrideAuthorized => false;
        public bool PolicyChangeAuthorized => false;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Result Evaluate(Request request, IReadOnlyList<Challenge> challenges, IReadOnlyList<Response> responses)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Proposal is null || request.Seats is null || request.Votes is null ||
            challenges is null || responses is null)
            throw new ArgumentException("Missing synthetic contestation population.");

        var seats = Snapshot(request.Seats, 6, 6);
        var votes = Snapshot(request.Votes, 0, MaximumDeclarations);
        var declaredChallenges = Snapshot(challenges, 0, MaximumDeclarations);
        var declaredResponses = Snapshot(responses, 0, MaximumDeclarations);
        var cutoff = request.DeliberationCutoffUtc.ToUniversalTime();
        var asOf = request.ReviewAsOfUtc.ToUniversalTime();
        // The fixture uses the existing static organization only; no dynamic
        // identity, free-form affiliation or live registry is accepted or read.
        var fixtureIds = RacOrganization.All.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        if (!request.SyntheticMode || !Fictional(request.Proposal.Id, "synthetic-proposal-") ||
            !fixtureIds.Contains(request.Proposal.AuthorId) || !Digest(request.Proposal.ProposalSha256) ||
            !Digest(request.Proposal.PolicySha256) || !ValidScope(request.ExpectedScope) ||
            !Digest(request.CurrentPolicySha256) || cutoff == default || asOf == default ||
            seats.Any(x => x is null || !fixtureIds.Contains(x.MemberId)) ||
            votes.Any(x => x is null || !fixtureIds.Contains(x.MemberId) ||
                !Digest(x.ManifestSha256) || !Digest(x.ArgumentSha256) ||
                !FixtureReviewer(x.Declaration, fixtureIds) || x.Declaration.ReviewerId != x.MemberId) ||
            declaredChallenges.Any(x => x is null || !fixtureIds.Contains(x.ChallengerId) ||
                !ValidScope(x.Binding) || !Digest(x.EvidenceSha256)) ||
            declaredResponses.Any(x => x is null || !fixtureIds.Contains(x.ChallengerId) ||
                !ValidScope(x.Binding) || !Digest(x.ChallengeEvidenceSha256) || !Digest(x.EvidenceSha256) ||
                !FixtureReviewer(x.Reviewer, fixtureIds) || !Enum.IsDefined(x.Outcome)))
            throw new ArgumentException("Invalid fictional contestation metadata.");

        var council = RacParliamentDeliberation.Evaluate(request.Proposal, RacOrganization.All, seats, votes,
            request.CurrentPolicySha256, cutoff);
        var actualScope = new Scope(request.Proposal.ProposalSha256, request.Proposal.PolicySha256,
            council.ManifestSha256, council.EvidenceSha256);
        var dissent = council.DissentingMembers.ToHashSet(StringComparer.Ordinal);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        if (request.ExpectedScope != actualScope || request.CurrentPolicySha256 != request.Proposal.PolicySha256)
            findings.Add("DELIBERATION_SCOPE_MISMATCH");
        if (cutoff < request.Proposal.FrozenUtc || cutoff >= request.Proposal.ExpiresUtc || asOf <= cutoff ||
            asOf >= request.Proposal.ExpiresUtc || asOf - cutoff > TimeSpan.FromDays(7))
            findings.Add("CONTESTATION_WINDOW_CLOSED");
        // A packet cannot repair integrity, quorum, scope or review defects in
        // the underlying council. The expected negative-review/dissent signals
        // remain visible and are not interpreted as defects to be overridden.
        if (council.Reasons.Any(x => x is not ("DISSENT_RECORDED" or
            "RISK_REVIEW_NOT_SUPPORT" or "AUDIT_REVIEW_NOT_SUPPORT")))
            findings.Add("DELIBERATION_REVIEW_INCOMPLETE");
        if (dissent.Count == 0)
            findings.Add("NO_DECLARED_DISSENT");

        var canonicalChallenges = declaredChallenges.Select(x => x with
        {
            SubmittedUtc = x.SubmittedUtc.ToUniversalTime()
        }).OrderBy(x => x.ChallengerId, StringComparer.Ordinal).ThenBy(x => x.EvidenceSha256, StringComparer.Ordinal)
            .ThenBy(x => x.SubmittedUtc).ThenBy(x => JsonSerializer.Serialize(x.Binding), StringComparer.Ordinal).ToArray();
        var canonicalResponses = declaredResponses.Select(x => x with
        {
            ReviewedUtc = x.ReviewedUtc.ToUniversalTime()
        }).OrderBy(x => x.ChallengerId, StringComparer.Ordinal).ThenBy(x => x.EvidenceSha256, StringComparer.Ordinal)
            .ThenBy(x => x.ReviewedUtc).ThenBy(x => x.Outcome)
            .ThenBy(x => x.ChallengeEvidenceSha256, StringComparer.Ordinal)
            .ThenBy(x => JsonSerializer.Serialize(x.Binding), StringComparer.Ordinal)
            .ThenBy(x => JsonSerializer.Serialize(x.Reviewer), StringComparer.Ordinal).ToArray();
        var byChallenge = canonicalChallenges.ToLookup(x => x.ChallengerId, StringComparer.Ordinal);
        var byResponse = canonicalResponses.ToLookup(x => x.ChallengerId, StringComparer.Ordinal);
        if (!dissent.SetEquals(canonicalChallenges.Select(x => x.ChallengerId)) ||
            !dissent.SetEquals(canonicalResponses.Select(x => x.ChallengerId)))
            findings.Add("CONTESTATION_SCOPE_INCOMPLETE_OR_FOREIGN");

        var contextArtifacts = votes.Select(x => x.ArgumentSha256)
            .Concat(votes.Select(x => x.ManifestSha256)).Concat(votes.Select(x => x.Declaration.SourceSha256))
            .Append(actualScope.ProposalSha256).Append(actualScope.PolicySha256)
            .Append(actualScope.ManifestSha256).Append(actualScope.DeliberationEvidenceSha256)
            .ToHashSet(StringComparer.Ordinal);
        var challengeAndResponseArtifacts = canonicalChallenges.Select(x => x.EvidenceSha256)
            .Concat(canonicalResponses.Select(x => x.EvidenceSha256)).ToArray();
        if (challengeAndResponseArtifacts.Any(contextArtifacts.Contains) ||
            challengeAndResponseArtifacts.Distinct(StringComparer.Ordinal).Count() != challengeAndResponseArtifacts.Length)
            findings.Add("CONTESTATION_ARTIFACT_ALIASED_OR_REUSED");

        foreach (var dissenter in dissent)
        {
            var submitted = byChallenge[dissenter].ToArray();
            var reviewed = byResponse[dissenter].ToArray();
            if (submitted.Length != 1 || reviewed.Length != 1)
            {
                findings.Add("CONTESTATION_MISSING_OR_AMBIGUOUS");
                continue;
            }
            var challenge = submitted[0];
            var response = reviewed[0];
            if (challenge.Binding != actualScope || response.Binding != actualScope ||
                response.ChallengeEvidenceSha256 != challenge.EvidenceSha256 ||
                response.Reviewer.SourceSha256 != challenge.EvidenceSha256)
                findings.Add("CONTESTATION_BINDING_MISMATCH");
            if (challenge.SubmittedUtc <= cutoff || challenge.SubmittedUtc >= response.ReviewedUtc ||
                response.ReviewedUtc > asOf)
                findings.Add("CONTESTATION_CHRONOLOGY_INVALID");
            // An external fictional identity is required, never a real actor
            // grant. Existing documentary screening remains unverified.
            if (!Fictional(response.Reviewer.ReviewerId, "synthetic-reviewer-") ||
                RacIndependentReviewerScreening.Inspect(response.Reviewer, challenge.EvidenceSha256,
                    fixtureIds).State != "DECLARED_UNVERIFIED")
                findings.Add("CONTESTATION_REVIEW_CONFLICT_OR_UNDECLARED");
            if (response.Outcome != Outcome.Documented)
                findings.Add("CONTESTATION_RESPONSE_INSUFFICIENT");
        }

        var evidence = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_CONTESTATION_V1", request.SyntheticMode,
            request.ExpectedScope, ActualScope = actualScope, request.CurrentPolicySha256,
            DeliberationCutoffUtc = cutoff, ReviewAsOfUtc = asOf,
            Challenges = canonicalChallenges, Responses = canonicalResponses
        })));
        var documented = findings.Count == 0;
        return new(documented ? "SYNTHETIC_CONTESTATION_DOCUMENTED_ONLY" :
            "INCOMPLETE_SYNTHETIC_CONTESTATION", dissent.Count, documented ? dissent.Count : 0,
            council.RiskVetoDeclared, Array.AsReadOnly(findings.ToArray()), evidence);
    }

    private static bool ValidScope(Scope? scope) => scope is not null && Digest(scope.ProposalSha256) &&
        Digest(scope.PolicySha256) && Digest(scope.ManifestSha256) && Digest(scope.DeliberationEvidenceSha256);
    private static bool FixtureReviewer(RacIndependentReviewerScreening.Declaration? declaration,
        IReadOnlySet<string> fixtureIds) => declaration is not null &&
        (fixtureIds.Contains(declaration.ReviewerId) || Fictional(declaration.ReviewerId, "synthetic-reviewer-")) &&
        Digest(declaration.SourceSha256) && Fictional(declaration.Affiliation, "synthetic-") &&
        Fictional(declaration.ReplicationReference, "synthetic-");
    private static bool Fictional(string? value, string prefix) => value is { Length: <= 80 } &&
        value.Length > prefix.Length && value.StartsWith(prefix, StringComparison.Ordinal) &&
        value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool Digest(string? value) => value is { Length: 64 } && value.Any(c => c != '0') &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static T[] Snapshot<T>(IReadOnlyList<T> source, int min, int max)
    {
        var count = source.Count;
        if (count < min || count > max)
            throw new ArgumentException("Invalid synthetic contestation population dimensions.");
        var result = new T[count];
        try
        {
            for (var i = 0; i < count; i++)
                result[i] = source[i];
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Declared synthetic contestation population changed.");
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Declared synthetic contestation population changed.");
        }
        if (source.Count != count)
            throw new ArgumentException("Declared synthetic contestation population changed.");
        return result;
    }
}
