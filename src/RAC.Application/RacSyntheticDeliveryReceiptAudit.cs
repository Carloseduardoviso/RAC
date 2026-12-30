using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Read-only reconciliation of fictional report receipt declarations.
/// No transport, agent message creation, retry, delivery, routing or external access.</summary>
public static class RacSyntheticDeliveryReceiptAudit
{
    public sealed record Expected(string ReportId,string ChannelId,DateTimeOffset DeclaredUtc,string Digest);
    public sealed record Receipt(string ReportId,string ChannelId,string Status,DateTimeOffset ObservedUtc,string Digest);
    public sealed record Report(int ExpectedCount,int MatchingDeclarations,int MissingCount,int FailureCount,
        IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool DeliveryVerified=>false;
        public bool MessageSent=>false;
        public bool RetryScheduled=>false;
        public bool ExternalActionAuthorized=>false;
    }

    public static Report Inspect(string mode,DateTimeOffset asOf,IReadOnlyList<Expected> expected,
        IReadOnlyList<Receipt> receipts)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||expected is null||receipts is null||
           expected.Count is <1 or >1000||receipts.Count>1000)
            throw new ArgumentException("Bounded fictional declarations required.");
        asOf=asOf.ToUniversalTime();
        var planned=expected.ToArray();var observed=receipts.ToArray();
        if(planned.Any(x=>x is null||!Demo(x.ReportId)||!Demo(x.ChannelId)||x.DeclaredUtc==default||
            x.DeclaredUtc>asOf||!Digest(x.Digest))||
            planned.Select(x=>x.ReportId).Distinct(StringComparer.Ordinal).Count()!=planned.Length)
            throw new ArgumentException("Invalid or duplicate expected declaration.");
        var ids=planned.Select(x=>x.ReportId).ToHashSet(StringComparer.Ordinal);
        if(observed.Any(x=>x is null||!ids.Contains(x.ReportId)||!Demo(x.ChannelId)||x.ObservedUtc==default||
            !Digest(x.Digest)||x.Status is not ("RECORDED_DECLARATION" or "FAILURE_DECLARATION"))||
            observed.Select(x=>x.ReportId).Distinct(StringComparer.Ordinal).Count()!=observed.Length)
            throw new ArgumentException("Invalid or duplicate receipt declaration.");
        planned=planned.Select(x=>x with{DeclaredUtc=x.DeclaredUtc.ToUniversalTime()})
            .OrderBy(x=>x.ReportId,StringComparer.Ordinal).ToArray();
        observed=observed.Select(x=>x with{ObservedUtc=x.ObservedUtc.ToUniversalTime()})
            .OrderBy(x=>x.ReportId,StringComparer.Ordinal).ToArray();
        var known=observed.ToDictionary(x=>x.ReportId,StringComparer.Ordinal);
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        int matched=0,missing=0,failed=0;
        foreach(var item in planned)
        {
            if(!known.TryGetValue(item.ReportId,out var row))
            {
                missing++;findings.Add("MISSING_DECLARATION:"+item.ReportId);continue;
            }
            bool consistent=true;
            if(row.ChannelId!=item.ChannelId){findings.Add("CHANNEL_MISMATCH:"+item.ReportId);consistent=false;}
            if(row.Digest!=item.Digest){findings.Add("DIGEST_MISMATCH:"+item.ReportId);consistent=false;}
            if(row.ObservedUtc<item.DeclaredUtc||row.ObservedUtc>asOf)
            {findings.Add("OBSERVATION_TIME_INVALID:"+item.ReportId);consistent=false;}
            if(row.Status=="FAILURE_DECLARATION"){failed++;findings.Add("FAILURE_DECLARED:"+item.ReportId);consistent=false;}
            if(consistent)matched++;
        }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_DELIVERY_RECEIPT_V1",AsOf=asOf,Expected=planned,Receipts=observed})));
        return new(planned.Length,matched,missing,failed,Array.AsReadOnly(findings.ToArray()),digest);
    }
    private static bool Demo(string? x)=>x is {Length:>5 and <=80}&&x.StartsWith("demo-",StringComparison.Ordinal)&&
        x.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    private static bool Digest(string? s)=>s is {Length:64}&&s.Any(c=>c!='0')&&
        s.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
