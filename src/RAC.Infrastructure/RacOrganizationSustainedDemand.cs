using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Read/record contract for persisted sustained demand. No authorization to
// hire, expand permissions or change risk; legacy Boolean rows are not evidence.
internal static class RacOrganizationSustainedDemand
{
    internal const int MaximumJsonChars=65536;
    private const int MaximumSourceRows=10000;

    internal static RacOrganizationDemandEvaluationEvidence Create(RacOrganizationDemandEvaluation header,
        RacOrganizationEvaluationPolicy policy,int capacity,IReadOnlyList<RacOrganizationDemand.Gap> gaps)
    {
        if(header.Id==Guid.Empty||capacity<=0||policy.RecordedUtc>header.RecordedUtc||
            header.HasGap!=(gaps.Count>0))throw new InvalidOperationException("Demand evidence inconsistent.");
        var json=Canonical(gaps,capacity);
        var receipt=new RacOrganizationDemandEvaluationEvidence{EvaluationId=header.Id,RecordedUtc=header.RecordedUtc.ToUniversalTime(),
            PolicyRecordedUtc=policy.RecordedUtc.ToUniversalTime(),CapacityPerSpecialist=capacity,GapsJson=json};
        receipt.EvidenceSha256=Digest(receipt);
        return receipt;
    }

    private static string Canonical(IEnumerable<RacOrganizationDemand.Gap> gaps,int capacity)
    {
        if(capacity<=0)throw new InvalidOperationException("Demand assumption invalid.");
        var rows=gaps.OrderBy(x=>x.Role,StringComparer.Ordinal).ThenBy(x=>x.Asset,StringComparer.Ordinal).ToArray();
        if(rows.Length>MaximumSourceRows||rows.GroupBy(x=>(x.Role,x.Asset)).Any(g=>g.Count()!=1))
            throw new InvalidOperationException("Demand scope invalid.");
        foreach(var row in rows)
        {
            var expected=RacOrganizationFactory.Create("virtual-validation","Validation",row.Role,row.Asset);
            if(expected.Role!=row.Role||expected.Asset!=row.Asset||row.PendingTasks is <=0 or >MaximumSourceRows||
                row.AvailableCapacity<0||row.AvailableCapacity>(long)MaximumSourceRows*capacity||row.AvailableCapacity%capacity!=0||
                row.PendingAgents is <0 or >MaximumSourceRows||row.MissingAgents<=0||row.PendingTasks<=row.AvailableCapacity||
                row.MissingAgents!=Math.Max(0,(row.PendingTasks-row.AvailableCapacity+capacity-1)/capacity-row.PendingAgents))
                throw new InvalidOperationException("Demand gap invalid.");
        }
        if(rows.Sum(x=>x.PendingTasks)>MaximumSourceRows)throw new InvalidOperationException("Demand source capacity exceeded.");
        var json=JsonSerializer.Serialize(rows);
        if(json.Length>MaximumJsonChars)throw new InvalidOperationException("Demand evidence exceeds bound.");
        return json;
    }

    private static string Digest(RacOrganizationDemandEvaluationEvidence row)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Version=1,row.EvaluationId,row.RecordedUtc,row.PolicyRecordedUtc,row.CapacityPerSpecialist,row.GapsJson
        })));

    private static IReadOnlyList<RacOrganizationDemand.Gap>? Validate(
        RacOrganizationDemandEvaluation header,RacOrganizationDemandEvaluationEvidence? receipt,
        RacOrganizationEvaluationPolicy policy,int capacity)
    {
        if(receipt is null||receipt.EvaluationId!=header.Id||receipt.RecordedUtc!=header.RecordedUtc||
            receipt.RecordedUtc.Offset!=TimeSpan.Zero||receipt.PolicyRecordedUtc.Offset!=TimeSpan.Zero||
            receipt.PolicyRecordedUtc!=policy.RecordedUtc||receipt.RecordedUtc<receipt.PolicyRecordedUtc||
            receipt.CapacityPerSpecialist!=capacity||receipt.GapsJson is not{Length:>=2 and <=MaximumJsonChars}||
            receipt.EvidenceSha256 is not{Length:64}||!string.Equals(receipt.EvidenceSha256,Digest(receipt),StringComparison.Ordinal))
            return null;
        try
        {
            var gaps=JsonSerializer.Deserialize<RacOrganizationDemand.Gap[]>(receipt.GapsJson);
            if(gaps is null||gaps.Any(x=>x is null)||header.HasGap!=(gaps.Length>0)||
                !string.Equals(Canonical(gaps,capacity),receipt.GapsJson,StringComparison.Ordinal))return null;
            return gaps;
        }
        catch(Exception ex) when(ex is JsonException or ArgumentException or InvalidOperationException or OverflowException)
        {return null;}
    }

    internal static async Task<HashSet<(string Role,string? Asset)>> ReadScopesAsync(RacDbContext db,int capacity,
        RacOrganizationEvaluationPolicy policy,DateTimeOffset now,DateTimeOffset? lastProvisioning,
        TimeSpan interval,int count,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(db.Database.CurrentTransaction is null||db.Database.CurrentTransaction.GetDbTransaction().IsolationLevel!=System.Data.IsolationLevel.Serializable||
            capacity<=0||count is <2 or >1000||interval<TimeSpan.FromMinutes(1)||interval>TimeSpan.FromDays(30))
            throw new InvalidOperationException("Invalid sustained demand boundary.");
        // Select latest global consecutive windows first. Never skip a stale,
        // empty, unrelated or legacy observation in search of an older match.
        var headers=await db.OrganizationDemandEvaluations.AsNoTracking().OrderByDescending(x=>x.RecordedUtc)
            .Take(count).ToListAsync(ct);
        if(headers.Count!=count)return [];
        var ids=headers.Select(x=>x.Id).ToArray();
        var receipts=await db.OrganizationDemandEvaluationEvidence.AsNoTracking()
            .Where(x=>ids.Contains(x.EvaluationId)).ToDictionaryAsync(x=>x.EvaluationId,ct);
        HashSet<(string Role,string? Asset)>? intersection=null;
        DateTimeOffset? previous=null;
        foreach(var header in headers)
        {
            ct.ThrowIfCancellationRequested();
            if(header.RecordedUtc>now||(lastProvisioning.HasValue&&header.RecordedUtc<=lastProvisioning.Value))return [];
            var elapsed=(previous??now)-header.RecordedUtc;
            if(elapsed>interval+interval||(previous.HasValue&&elapsed<interval))return [];
            var gaps=Validate(header,receipts.GetValueOrDefault(header.Id),policy,capacity);
            if(gaps is null||gaps.Count==0)return [];
            var scopes=gaps.Select(x=>(x.Role,x.Asset)).ToHashSet();
            if(intersection is null)intersection=scopes;
            else intersection.IntersectWith(scopes);
            if(intersection.Count==0)return [];
            previous=header.RecordedUtc;
        }
        return intersection??[];
    }
}