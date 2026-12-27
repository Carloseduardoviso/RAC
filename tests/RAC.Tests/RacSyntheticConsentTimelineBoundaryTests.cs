using RAC.Application;

namespace RAC.Tests;

public sealed class RacSyntheticConsentTimelineBoundaryTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static string Hash(char c)=>new(c,64);
    private static RacSyntheticConsentTimeline.ConsentScope Scope()
        =>new("synthetic-consent-a","synthetic-owner-a","synthetic-institution-a","synthetic-account-a",
            RacSyntheticConsentTimeline.DataCategory.AccountMetadata,RacSyntheticConsentTimeline.Purpose.ReconciliationReview);
    private static RacSyntheticConsentTimeline.ConsentEvent Grant(RacSyntheticConsentTimeline.ConsentScope scope)
        =>new(scope,1,RacSyntheticConsentTimeline.EventKind.Granted,Now.AddDays(-3),Now.AddDays(-1),
            Now.AddDays(2),Hash('A'),null);
    private static RacSyntheticConsentTimeline.ConsentEvent Revoke(RacSyntheticConsentTimeline.ConsentScope scope)
        =>new(scope,2,RacSyntheticConsentTimeline.EventKind.Revoked,Now.AddHours(-2),Now.AddHours(-1),
            null,Hash('B'),Hash('A'));

    [Fact]
    public void Zero_placeholders_and_reused_grant_receipt_cannot_prove_revocation_documentation()
    {
        var scope=Scope();
        var grant=Grant(scope);
        var revoke=Revoke(scope);
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant with {EvidenceSha256=Hash('0')}],Now),
            "INVALID_DECLARED_CONSENT_EVENT");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant,revoke with {EvidenceSha256=Hash('0')}],Now),
            "INVALID_DECLARED_CONSENT_EVENT");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant,revoke with {GrantEvidenceSha256=Hash('0')}],Now),
            "INVALID_DECLARED_CONSENT_EVENT");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant,revoke with {EvidenceSha256=grant.EvidenceSha256}],Now),
            "REVOCATION_BINDING_INVALID");
    }

    [Fact]
    public void Revocation_documentation_cannot_be_available_before_its_declared_grant()
    {
        var scope=Scope();
        var grant=Grant(scope);
        var revoke=Revoke(scope) with {EffectiveUtc=Now.AddDays(-2),AvailableUtc=Now.AddHours(-36)};
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant,revoke],Now),"REVOCATION_BINDING_INVALID");
    }

    private static void AssertBlocked(RacSyntheticConsentTimeline.Assessment result,string reason)
    {
        Assert.Equal("DECLARED_CONSENT_BLOCKED",result.Status);
        Assert.Contains(reason,result.Reasons);
        Assert.Null(result.EvidenceSha256);
        Assert.False(result.ConsentVerified);
        Assert.False(result.OwnerAuthenticated);
        Assert.False(result.AccessAuthorized);
        Assert.False(result.TransferAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}
