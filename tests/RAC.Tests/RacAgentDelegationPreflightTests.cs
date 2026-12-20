using RAC.Api.Security;
using static RAC.Api.Security.RacAgentDelegationPreflight;

namespace RAC.Tests;

public sealed class RacAgentDelegationPreflightTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly Agent Ana = new("ana", "COORDINATION");
    private static readonly Agent Rebeca = new("rebeca", "RESEARCH");
    private static readonly Agent Carlos = new("carlos", "RISK");

    private static Proposal Sample() =>
        new("task-1", "scope-1", Ana, Rebeca, Carlos, RacAgentCompetencies.CollectiveReview, Now.AddMinutes(10));

    [Fact]
    public void MatchingExistingClaimsOnlyAllowSubmissionForIndependentReview()
    {
        var result = Evaluate(Sample(), Now);
        Assert.True(result.CanSubmitForReview);
        Assert.True(result.RequiresIndependentReview);
        Assert.False(result.GrantsPermission);
        Assert.False(result.TradingAuthorized);
        Assert.Equal("INDEPENDENT_REVIEW_PENDING", result.Reason);
    }

    [Theory]
    [InlineData("risk")]
    [InlineData("risk.assessment")]
    [InlineData("coordination")]
    [InlineData("memory.individual.read")]
    [InlineData("organization.lifecycle.review")]
    [InlineData("evidence.inspect")]
    [InlineData("scientific.assessment.record")]
    [InlineData("trade.real")]
    [InlineData("Collective.Review")]
    [InlineData("")]
    public void CannotDelegateProtectedOrUnknownCapabilities(string capability)
    {
        var result = Evaluate(Sample() with { Capability = capability }, Now);
        Assert.Equal("CAPABILITY_NOT_DELEGABLE", result.Reason);
        Assert.False(result.CanSubmitForReview);
        Assert.False(result.GrantsPermission);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void DistinctRiskReviewerCannotBeRequesterOrRecipient()
    {
        Assert.Equal("SEPARATION_REQUIRED", Evaluate(Sample() with { Recipient = Carlos }, Now).Reason);
        Assert.Equal("SEPARATION_REQUIRED", Evaluate(Sample() with { Requester = Carlos }, Now).Reason);
        Assert.Equal("SEPARATION_REQUIRED", Evaluate(Sample() with { Recipient = Ana }, Now).Reason);
        Assert.Equal("INDEPENDENT_RISK_REQUIRED", Evaluate(Sample() with { Recipient = Carlos, RiskReviewer = Rebeca }, Now).Reason);
    }

    [Fact]
    public void RejectsRoleSpoofingAndUnknownIdentity()
    {
        Assert.Equal("UNKNOWN_IDENTITY", Evaluate(Sample() with { RiskReviewer = new("rebeca", "RISK") }, Now).Reason);
        Assert.Equal("UNKNOWN_IDENTITY", Evaluate(Sample() with { Recipient = new("new-agent", "RESEARCH") }, Now).Reason);
        Assert.Equal("UNKNOWN_IDENTITY", Evaluate(Sample() with { Requester = new("ANA", "COORDINATION") }, Now).Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("scope/other")]
    [InlineData("scope\n2")]
    public void RejectsMalformedScopeAndTask(string value)
    {
        Assert.Equal("INVALID_SCOPE", Evaluate(Sample() with { ScopeId = value }, Now).Reason);
        Assert.Equal("INVALID_SCOPE", Evaluate(Sample() with { TaskId = value }, Now).Reason);
    }

    [Fact]
    public void RejectsExpiredAndOversizedScope()
    {
        Assert.Equal("EXPIRED", Evaluate(Sample() with { ExpiresAt = Now }, Now).Reason);
        Assert.Equal("EXPIRED", Evaluate(Sample() with { ExpiresAt = Now.AddSeconds(-1) }, Now).Reason);
        Assert.Equal("INVALID_SCOPE", Evaluate(Sample() with { ScopeId = new string('a', 81) }, Now).Reason);
    }
    [Fact]
    public void RejectsUnboundedDelegationExpiry()
    {
        var result = Evaluate(Sample() with { ExpiresAt = DateTimeOffset.MaxValue }, Now);
        Assert.Equal("SCOPE_EXPIRY_REQUIRED", result.Reason);
        Assert.False(result.CanSubmitForReview);
        Assert.False(result.GrantsPermission);
        Assert.False(result.TradingAuthorized);
    }
}
