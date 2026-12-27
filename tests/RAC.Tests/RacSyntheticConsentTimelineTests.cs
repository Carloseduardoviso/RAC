using RAC.Application;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacSyntheticConsentTimelineTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static string Hash(char c)=>new(c,64);
    private static RacSyntheticConsentTimeline.ConsentScope Scope(
        RacSyntheticConsentTimeline.DataCategory category=RacSyntheticConsentTimeline.DataCategory.AccountMetadata)
        =>new("synthetic-consent-a","synthetic-owner-a","synthetic-institution-a","synthetic-account-a",
            category,RacSyntheticConsentTimeline.Purpose.ReconciliationReview);

    private static RacSyntheticConsentTimeline.ConsentEvent Grant(RacSyntheticConsentTimeline.ConsentScope scope)
        =>new(scope,1,RacSyntheticConsentTimeline.EventKind.Granted,Now.AddDays(-2),Now.AddDays(-1),
            Now.AddDays(2),Hash('A'),null);

    private static RacSyntheticConsentTimeline.ConsentEvent Revoke(RacSyntheticConsentTimeline.ConsentScope scope)
        =>new(scope,2,RacSyntheticConsentTimeline.EventKind.Revoked,Now.AddHours(-2),Now.AddHours(-1),
            null,Hash('B'),Hash('A'));

    [Fact]
    public void Declared_current_synthetic_scope_never_authorizes_access_or_confirms_official_consent()
    {
        foreach(var category in new[]{RacSyntheticConsentTimeline.DataCategory.AccountMetadata,
            RacSyntheticConsentTimeline.DataCategory.TransactionMetadata})
        {
            var scope=Scope(category);
            var result=RacSyntheticConsentTimeline.Evaluate(scope,[Grant(scope)],Now);
            Assert.Equal("DECLARED_CURRENT_METADATA_ONLY",result.Status);
            Assert.Empty(result.Reasons);
            Assert.NotNull(result.EvidenceSha256);
            AssertNoAuthority(result);
            var json=JsonSerializer.Serialize(result);
            Assert.DoesNotContain(scope.OwnerId,json);
            Assert.DoesNotContain(scope.AccountId,json);
            Assert.DoesNotContain(Hash('A'),json);
        }
    }

    [Fact]
    public void Foreign_scope_even_when_future_is_blocked_without_leaking_identity_or_evidence()
    {
        var scope=Scope();
        var grant=Grant(scope);
        var alternatives=new[]
        {
            scope with {OwnerId="synthetic-owner-foreign"},
            scope with {InstitutionId="synthetic-institution-foreign"},
            scope with {AccountId="synthetic-account-foreign"},
            scope with {ConsentId="synthetic-consent-foreign"},
            scope with {Category=RacSyntheticConsentTimeline.DataCategory.TransactionMetadata}
        };
        foreach(var foreign in alternatives)
        {
            var result=RacSyntheticConsentTimeline.Evaluate(scope,
                [grant,Revoke(foreign) with {AvailableUtc=Now.AddDays(1),EvidenceSha256=Hash('F')}],Now);
            AssertBlocked(result,"CONSENT_SCOPE_MISMATCH");
            var json=JsonSerializer.Serialize(result);
            Assert.DoesNotContain("foreign",json);
            Assert.DoesNotContain(Hash('F'),json);
        }
    }

    [Fact]
    public void Missing_grant_or_exact_expiration_cannot_be_interpreted_as_current()
    {
        var scope=Scope();
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[],Now),"CONSENT_GRANT_MISSING");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[Revoke(scope)],Now),"CONSENT_GRANT_MISSING");
        var atExpiry=Grant(scope) with {ExpiresUtc=Now};
        var result=RacSyntheticConsentTimeline.Evaluate(scope,[atExpiry],Now);
        Assert.Equal("DECLARED_EXPIRED_METADATA_ONLY",result.Status);
        Assert.NotNull(result.EvidenceSha256);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Known_exact_revocation_is_terminal_even_at_effective_cutoff()
    {
        var scope=Scope();
        var revoke=Revoke(scope) with {EffectiveUtc=Now,AvailableUtc=Now};
        var result=RacSyntheticConsentTimeline.Evaluate(scope,[Grant(scope),revoke],Now);
        Assert.Equal("DECLARED_REVOKED_METADATA_ONLY",result.Status);
        Assert.NotNull(result.EvidenceSha256);
        AssertNoAuthority(result);
        var later=RacSyntheticConsentTimeline.Evaluate(scope,[Grant(scope),revoke],Now.AddDays(5));
        Assert.Equal("DECLARED_REVOKED_METADATA_ONLY",later.Status);
        AssertNoAuthority(later);
    }

    [Fact]
    public void Revocation_binding_and_event_chronology_must_be_exact()
    {
        var scope=Scope();
        var grant=Grant(scope);
        var revoke=Revoke(scope);
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,
            [grant,revoke with {GrantEvidenceSha256=Hash('F')}],Now),"REVOCATION_BINDING_INVALID");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,
            [grant,revoke with {EffectiveUtc=grant.EffectiveUtc.AddTicks(-1)}],Now),"REVOCATION_BINDING_INVALID");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,
            [grant,revoke with {AvailableUtc=revoke.EffectiveUtc.AddTicks(-1)}],Now),"INVALID_DECLARED_CONSENT_EVENT");
    }

    [Fact]
    public void Known_revision_conflict_or_regrant_cannot_fall_back_to_old_grant()
    {
        var scope=Scope();
        var grant=Grant(scope);
        var revoke=Revoke(scope);
        var a=RacSyntheticConsentTimeline.Evaluate(scope,[grant],Now);
        var duplicate=RacSyntheticConsentTimeline.Evaluate(scope,[grant,grant],Now);
        Assert.Equal(a.EvidenceSha256,duplicate.EvidenceSha256);
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,
            [grant,grant with {EvidenceSha256=Hash('F')}],Now),"CONFLICTING_CONSENT_REVISION");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,
            [grant,revoke,Grant(scope) with {Revision=3,EffectiveUtc=Now,AvailableUtc=Now,EvidenceSha256=Hash('C')}],Now),
            "INVALID_DECLARED_CONSENT_EVENT");
    }

    [Fact]
    public void Future_unavailable_same_scope_revision_is_invisible_to_historical_state_and_digest()
    {
        var scope=Scope();
        var grant=Grant(scope);
        var knownLater=Revoke(scope) with {AvailableUtc=Now.AddHours(1)};
        var futureInvalid=knownLater with {Revision=99,EvidenceSha256="invalid"};
        var old=RacSyntheticConsentTimeline.Evaluate(scope,[grant],Now);
        var historical=RacSyntheticConsentTimeline.Evaluate(scope,[knownLater,grant,futureInvalid],Now);
        Assert.Equal("DECLARED_CURRENT_METADATA_ONLY",historical.Status);
        Assert.Equal(old.EvidenceSha256,historical.EvidenceSha256);
        var later=RacSyntheticConsentTimeline.Evaluate(scope,[grant,knownLater],Now.AddHours(1));
        Assert.Equal("DECLARED_REVOKED_METADATA_ONLY",later.Status);
        AssertNoAuthority(historical);
        AssertNoAuthority(later);
    }

    [Fact]
    public void Canonical_utc_order_and_bounded_synthetic_contract_fail_closed_on_malformed_input()
    {
        var scope=Scope();
        var grant=Grant(scope);
        var revoke=Revoke(scope);
        var expected=RacSyntheticConsentTimeline.Evaluate(scope,[grant,revoke],Now);
        var offset=TimeSpan.FromHours(-4);
        var actual=RacSyntheticConsentTimeline.Evaluate(scope,new[]{revoke,grant}.Select(x=>x with
        {
            EffectiveUtc=x.EffectiveUtc.ToOffset(offset),AvailableUtc=x.AvailableUtc.ToOffset(offset),
            ExpiresUtc=x.ExpiresUtc?.ToOffset(offset)
        }).ToArray(),Now.ToOffset(offset));
        Assert.Equal(expected.EvidenceSha256,actual.EvidenceSha256);
        Assert.Throws<ArgumentException>(()=>RacSyntheticConsentTimeline.Evaluate(scope with {OwnerId="real-owner"},[grant],Now));
        Assert.Throws<ArgumentException>(()=>RacSyntheticConsentTimeline.Evaluate(scope with {OwnerId="synthetic-owner-"},[grant],Now));
        Assert.Throws<ArgumentException>(()=>RacSyntheticConsentTimeline.Evaluate(scope,[grant],default));
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,Enumerable.Repeat(grant,1001).ToArray(),Now),
            "INVALID_DECLARED_CONSENT_BOUNDARY");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant with {EvidenceSha256="invalid"}],Now),
            "INVALID_DECLARED_CONSENT_EVENT");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant with {ExpiresUtc=null}],Now),
            "INVALID_DECLARED_CONSENT_EVENT");
        AssertBlocked(RacSyntheticConsentTimeline.Evaluate(scope,[grant with {Kind=(RacSyntheticConsentTimeline.EventKind)99}],Now),
            "INVALID_DECLARED_CONSENT_EVENT");
    }

    private static void AssertBlocked(RacSyntheticConsentTimeline.Assessment result,string reason)
    {
        Assert.Equal("DECLARED_CONSENT_BLOCKED",result.Status);
        Assert.Contains(reason,result.Reasons);
        Assert.Null(result.EvidenceSha256);
        AssertNoAuthority(result);
    }

    private static void AssertNoAuthority(RacSyntheticConsentTimeline.Assessment result)
    {
        Assert.False(result.ConsentVerified);
        Assert.False(result.OwnerAuthenticated);
        Assert.False(result.AccessAuthorized);
        Assert.False(result.TransferAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}
