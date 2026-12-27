using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Documentary point-in-time view of a strictly synthetic consent declaration.
/// Never authenticates a holder, verifies official consent, retrieves data,
/// or authorizes access, a transfer, or a financial operation.
/// </summary>
public static class RacSyntheticConsentTimeline
{
    private const int MaxEvents=1000;

    public enum DataCategory { AccountMetadata=1, TransactionMetadata=2 }
    public enum Purpose { ReconciliationReview=1 }
    public enum EventKind { Granted=1, Revoked=2 }

    public sealed record ConsentScope(string ConsentId,string OwnerId,string InstitutionId,string AccountId,
        DataCategory Category,Purpose Purpose);
    public sealed record ConsentEvent(ConsentScope Scope,int Revision,EventKind Kind,DateTimeOffset EffectiveUtc,
        DateTimeOffset AvailableUtc,DateTimeOffset? ExpiresUtc,string EvidenceSha256,string? GrantEvidenceSha256);

    public sealed record Assessment(string Status,IReadOnlyList<string> Reasons,string? EvidenceSha256)
    {
        public bool ConsentVerified=>false;
        public bool OwnerAuthenticated=>false;
        public bool AccessAuthorized=>false;
        public bool TransferAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Assessment Evaluate(ConsentScope scope,IReadOnlyList<ConsentEvent>? events,DateTimeOffset asOf)
    {
        if(!ValidScope(scope)||asOf==default)
            throw new ArgumentException("Invalid declared synthetic consent scope.");
        asOf=asOf.ToUniversalTime();
        static Assessment Block(string reason)=>new("DECLARED_CONSENT_BLOCKED",
            Array.AsReadOnly(new[]{reason}),null);

        var input=Snapshot(events);
        if(input is null||input.Any(x=>x is null))
            return Block("INVALID_DECLARED_CONSENT_BOUNDARY");
        // Exact declared scope precedes the historical cut, even for later
        // records: never filter away a foreign holder or account silently.
        if(input.Any(x=>x.Scope!=scope))
            return Block("CONSENT_SCOPE_MISMATCH");

        // An unavailable same-scope event cannot change the declared past.
        // This is not proof of completeness or the present official status.
        var known=input.Where(x=>x.AvailableUtc<=asOf).Select(x=>x with
        {
            EffectiveUtc=x.EffectiveUtc.ToUniversalTime(),
            AvailableUtc=x.AvailableUtc.ToUniversalTime(),
            ExpiresUtc=x.ExpiresUtc?.ToUniversalTime()
        }).ToArray();
        foreach(var row in known)
        {
            if(row.EffectiveUtc==default||row.AvailableUtc==default||row.EffectiveUtc>row.AvailableUtc||
                !Digest(row.EvidenceSha256)||
                row.Kind is not (EventKind.Granted or EventKind.Revoked)||
                row.Kind==EventKind.Granted&&(row.Revision!=1||row.GrantEvidenceSha256 is not null||
                    row.ExpiresUtc is null||row.ExpiresUtc<=row.EffectiveUtc)||
                row.Kind==EventKind.Revoked&&(row.Revision!=2||row.ExpiresUtc is not null||
                    !Digest(row.GrantEvidenceSha256)))
                return Block("INVALID_DECLARED_CONSENT_EVENT");
        }
        var canonical=known.Distinct().OrderBy(x=>x.Revision).ToArray();
        if(canonical.GroupBy(x=>x.Revision).Any(g=>g.Count()!=1))
            return Block("CONFLICTING_CONSENT_REVISION");

        var grant=canonical.SingleOrDefault(x=>x.Kind==EventKind.Granted);
        if(grant is null)return Block("CONSENT_GRANT_MISSING");
        var revocation=canonical.SingleOrDefault(x=>x.Kind==EventKind.Revoked);
        if(revocation is not null&&(revocation.GrantEvidenceSha256!=grant.EvidenceSha256||
            revocation.EvidenceSha256==grant.EvidenceSha256||
            revocation.EffectiveUtc<grant.EffectiveUtc||revocation.AvailableUtc<grant.AvailableUtc))
            return Block("REVOCATION_BINDING_INVALID");

        // A known revocation is terminal for this declared consent ID. The
        // half-open expiry is checked only when no known revocation exists.
        var status=revocation is not null?"DECLARED_REVOKED_METADATA_ONLY":
            asOf>=grant.ExpiresUtc!.Value?"DECLARED_EXPIRED_METADATA_ONLY":"DECLARED_CURRENT_METADATA_ONLY";
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_CONSENT_TIMELINE_V1",Scope=scope,AsOfUtc=asOf,Status=status,
            KnownEvents=canonical
        })));
        // Return only the documentary state and opaque aggregate digest,
        // never holder/account identifiers or individual source references.
        return new(status,[],digest);
    }

    private static ConsentEvent[]? Snapshot(IReadOnlyList<ConsentEvent>? values)
    {
        if(values is null)return null;
        try
        {
            int count=values.Count;
            if(count<0||count>MaxEvents)return null;
            var rows=new List<ConsentEvent>(count);
            foreach(var value in values)
            {
                if(rows.Count==count)return null;
                rows.Add(value);
            }
            return rows.Count==count&&values.Count==count?rows.ToArray():null;
        }
        catch(InvalidOperationException){return null;}
    }

    private static bool ValidScope(ConsentScope? scope)=>scope is not null&&
        FictionalId(scope.ConsentId,"synthetic-consent-")&&FictionalId(scope.OwnerId,"synthetic-owner-")&&
        FictionalId(scope.InstitutionId,"synthetic-institution-")&&FictionalId(scope.AccountId,"synthetic-account-")&&
        scope.Category is DataCategory.AccountMetadata or DataCategory.TransactionMetadata&&
        scope.Purpose==Purpose.ReconciliationReview;

    private static bool FictionalId(string? value,string prefix)=>value is {Length:<=80}&&
        value.Length>prefix.Length&&value.StartsWith(prefix,StringComparison.Ordinal)&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.Any(c=>c!='0')&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
