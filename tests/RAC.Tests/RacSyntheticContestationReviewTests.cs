using System.Text.Json;
using RAC.Application;
using Review = RAC.Application.RacSyntheticContestationReview;
using Council = RAC.Application.RacParliamentDeliberation;
using Screening = RAC.Application.RacIndependentReviewerScreening;

namespace RAC.Tests;

public sealed class RacSyntheticContestationReviewTests
{
    private static readonly DateTimeOffset Cutoff = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset AsOf = Cutoff.AddHours(1);
    private static readonly string Policy = new('A', 64), ProposalHash = new('B', 64);
    private static readonly Council.Seat[] Seats = [new("ana", "COORDINATION"), new("rebeca", "RESEARCH"),
        new("rafael", "INVESTMENT"), new("samuel", "ECONOMICS"), new("carlos", "RISK"), new("miguel", "AUDIT")];
    private static readonly Council.Proposal Proposal = new("synthetic-proposal-a", "daniel", ProposalHash,
        Policy, Cutoff.AddHours(-2), Cutoff.AddHours(2), 4);
    private static readonly string Manifest = Council.CreateManifest(Proposal, RacOrganization.All, Seats);
    private static readonly Council.Vote[] Votes = Seats.Select((s, i) =>
        new Council.Vote(s.MemberId, Manifest, s.MemberId == "carlos" ? "VETO" :
            s.MemberId == "rebeca" ? "OPPOSE" : "SUPPORT", new string((char)('1' + i), 64),
            Cutoff.AddMinutes(-30), new Screening.Declaration(s.MemberId, ProposalHash,
                "synthetic-affiliation", "synthetic-replication", false, false, false))).ToArray();
    private static readonly Council.Assessment Deliberation =
        Council.Evaluate(Proposal, RacOrganization.All, Seats, Votes, Policy, Cutoff);
    private static readonly Review.Scope Scope = new(ProposalHash, Policy, Manifest, Deliberation.EvidenceSha256);
    private static readonly Review.Request Request = new(Proposal, Scope, Policy, Cutoff, AsOf, Seats, Votes, true);
    private static readonly Review.Challenge First = new("carlos", Scope, new('7', 64), Cutoff.AddMinutes(10));
    private static readonly Review.Challenge Second = new("rebeca", Scope, new('8', 64), Cutoff.AddMinutes(15));
    private static Review.Response Respond(Review.Challenge challenge, string reviewer, char proof) =>
        new(challenge.ChallengerId, Scope, challenge.EvidenceSha256, new Screening.Declaration(reviewer,
            challenge.EvidenceSha256, "synthetic-affiliation", "synthetic-replication", false, false, false),
            new string(proof, 64), Cutoff.AddMinutes(30), Review.Outcome.Documented);
    private static readonly Review.Response FirstResponse = Respond(First, "synthetic-reviewer-a", 'C');
    private static readonly Review.Response SecondResponse = Respond(Second, "synthetic-reviewer-b", 'D');

    private static Review.Result Build(IReadOnlyList<Review.Challenge> challenges, IReadOnlyList<Review.Response> responses) =>
        Review.Evaluate(Request, challenges, responses);

    private static void AssertNoAuthority(Review.Result result)
    {
        Assert.False(result.IndependenceAuthenticated);
        Assert.False(result.ProposalApproved);
        Assert.False(result.ContestationResolved);
        Assert.False(result.RiskOverrideAuthorized);
        Assert.False(result.PolicyChangeAuthorized);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    private static void AssertBlocked(Review.Result result)
    {
        Assert.Equal("INCOMPLETE_SYNTHETIC_CONTESTATION", result.Status);
        Assert.Equal(2, result.DeclaredDissentCount);
        Assert.Equal(0, result.DocumentedChallengeCount);
        Assert.True(result.RiskVetoDeclared);
        Assert.NotEmpty(result.Findings);
        AssertNoAuthority(result);
    }

    [Fact]
    public void ExactDocumentedChallengesRetainPriorDissentAndRiskVetoWithoutResolution()
    {
        Assert.True(Deliberation.RiskVetoDeclared);
        Assert.Equal(2, Deliberation.DissentingMembers.Count);
        var result = Build([Second, First], [FirstResponse, SecondResponse]);
        Assert.Equal("SYNTHETIC_CONTESTATION_DOCUMENTED_ONLY", result.Status);
        Assert.Equal(2, result.DeclaredDissentCount);
        Assert.Equal(2, result.DocumentedChallengeCount);
        Assert.True(result.RiskVetoDeclared);
        Assert.Empty(result.Findings);
        AssertNoAuthority(result);
    }

    [Fact]
    public void NoDeclaredDissentCannotManufactureAContestationPacket()
    {
        var unanimous = Votes.Select(x => x with { Choice = "SUPPORT" }).ToArray();
        var assessment = Council.Evaluate(Proposal, RacOrganization.All, Seats, unanimous, Policy, Cutoff);
        var result = Review.Evaluate(Request with
        {
            Votes = unanimous, ExpectedScope = Scope with { DeliberationEvidenceSha256 = assessment.EvidenceSha256 }
        }, [], []);
        Assert.Equal("INCOMPLETE_SYNTHETIC_CONTESTATION", result.Status);
        Assert.Equal(0, result.DeclaredDissentCount);
        Assert.Equal(0, result.DocumentedChallengeCount);
        Assert.False(result.RiskVetoDeclared);
        AssertNoAuthority(result);
    }

    [Fact]
    public void MissingDuplicateForeignChallengeOrResponseCannotConcealDissent()
    {
        AssertBlocked(Build([First], [FirstResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse]));
        AssertBlocked(Build([First, Second, First], [FirstResponse, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse, SecondResponse, FirstResponse]));
        AssertBlocked(Build([First, Second with { ChallengerId = "miguel" }], [FirstResponse, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse, SecondResponse with { ChallengerId = "miguel" }]));
    }

    [Fact]
    public void EveryContextDigestIsBoundToRecomputedDeliberationAndPolicy()
    {
        foreach (var scope in new[] { Scope with { ProposalSha256 = new('E', 64) },
            Scope with { PolicySha256 = new('E', 64) }, Scope with { ManifestSha256 = new('E', 64) },
            Scope with { DeliberationEvidenceSha256 = new('E', 64) } })
        {
            AssertBlocked(Review.Evaluate(Request with { ExpectedScope = scope }, [First, Second], [FirstResponse, SecondResponse]));
            AssertBlocked(Build([First with { Binding = scope }, Second], [FirstResponse, SecondResponse]));
            AssertBlocked(Build([First, Second], [FirstResponse with { Binding = scope }, SecondResponse]));
        }
        AssertBlocked(Review.Evaluate(Request with { CurrentPolicySha256 = new('E', 64) }, [First, Second], [FirstResponse, SecondResponse]));
    }

    [Fact]
    public void ReviewerCannotBeAuthorChallengerInternalActorOrDeclareUnknownConflict()
    {
        foreach (var changed in new[] { FirstResponse.Reviewer with { ReviewerId = Proposal.AuthorId },
            FirstResponse.Reviewer with { ReviewerId = First.ChallengerId },
            FirstResponse.Reviewer with { ReviewerId = "miguel" },
            FirstResponse.Reviewer with { SourceSha256 = Second.EvidenceSha256 },
            FirstResponse.Reviewer with { AuthoredSource = true },
            FirstResponse.Reviewer with { FinancialConflict = null },
            FirstResponse.Reviewer with { SupervisoryConflict = true } })
            AssertBlocked(Build([First, Second], [FirstResponse with { Reviewer = changed }, SecondResponse]));
    }

    [Fact]
    public void ChallengeResponseAndContextArtifactsCannotBeReusedOrAliased()
    {
        foreach (var alias in new[] { Scope.ProposalSha256, Scope.PolicySha256, Scope.ManifestSha256,
            Scope.DeliberationEvidenceSha256, Votes[0].ArgumentSha256, Second.EvidenceSha256 })
            AssertBlocked(Build([First with { EvidenceSha256 = alias }, Second], [FirstResponse, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse with { EvidenceSha256 = First.EvidenceSha256 }, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse with { EvidenceSha256 = SecondResponse.EvidenceSha256 }, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse with { ChallengeEvidenceSha256 = Second.EvidenceSha256 }, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse with { Outcome = Review.Outcome.Insufficient }, SecondResponse]));
    }

    [Fact]
    public void StrictChronologyAndCurrentReviewWindowCannotBeBypassed()
    {
        AssertBlocked(Build([First with { SubmittedUtc = Cutoff }, Second], [FirstResponse, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse with { ReviewedUtc = First.SubmittedUtc }, SecondResponse]));
        AssertBlocked(Build([First, Second], [FirstResponse with { ReviewedUtc = AsOf.AddSeconds(1) }, SecondResponse]));
        AssertBlocked(Review.Evaluate(Request with { ReviewAsOfUtc = Proposal.ExpiresUtc }, [First, Second], [FirstResponse, SecondResponse]));
        AssertBlocked(Review.Evaluate(Request with { DeliberationCutoffUtc = Cutoff.AddSeconds(1) }, [First, Second], [FirstResponse, SecondResponse]));
    }

    [Fact]
    public void MalformedNonSyntheticOrUnboundedPacketFailsBeforeReview()
    {
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { SyntheticMode = false }, [First, Second], [FirstResponse, SecondResponse]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { Proposal = Proposal with { Id = "real-proposal" } }, [First, Second], [FirstResponse, SecondResponse]));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { Seats = Enumerable.Repeat(Seats[0], 65).ToArray() }, [], []));
        Assert.Throws<ArgumentException>(() => Build(Enumerable.Repeat(First, 65).ToArray(), []));
        Assert.Throws<ArgumentException>(() => Build([First, Second], Enumerable.Repeat(FirstResponse, 65).ToArray()));
        Assert.Throws<ArgumentException>(() => Build([First with { EvidenceSha256 = "bad" }, Second], [FirstResponse, SecondResponse]));
        Assert.Throws<ArgumentException>(() => Build([First, Second], [FirstResponse with { Outcome = (Review.Outcome)99 }, SecondResponse]));
        Assert.Throws<ArgumentException>(() => Build([First with { ChallengerId = "CARLOS" }, Second], [FirstResponse, SecondResponse]));
    }

    [Fact]
    public void CanonicalDigestOrderAndUtcOffsetsDoNotExposeIdsOrUnderlyingEvidence()
    {
        var original = Build([First, Second], [FirstResponse, SecondResponse]);
        Assert.Equal(64, original.EvidenceSha256.Length);
        var offset = TimeSpan.FromHours(-4);
        var reordered = Review.Evaluate(Request with { Seats = Seats.Reverse().ToArray(), Votes = Votes.Reverse().ToArray(),
            DeliberationCutoffUtc = Cutoff.ToOffset(offset), ReviewAsOfUtc = AsOf.ToOffset(offset) },
            [Second with { SubmittedUtc = Second.SubmittedUtc.ToOffset(offset) }, First],
            [SecondResponse, FirstResponse with { ReviewedUtc = FirstResponse.ReviewedUtc.ToOffset(offset) }]);
        Assert.Equal(original.EvidenceSha256, reordered.EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build([First, Second], [FirstResponse with { EvidenceSha256 = new('E', 64) }, SecondResponse]).EvidenceSha256);
        foreach (var result in new[] { original, Build([First], [FirstResponse]) })
        {
            var json = JsonSerializer.Serialize(result);
            foreach (var raw in new[] { First.ChallengerId, Second.ChallengerId, Proposal.Id,
                FirstResponse.Reviewer.ReviewerId, Scope.ProposalSha256, First.EvidenceSha256 })
                Assert.DoesNotContain(raw, json, StringComparison.Ordinal);
            AssertNoAuthority(result);
        }
    }
}
