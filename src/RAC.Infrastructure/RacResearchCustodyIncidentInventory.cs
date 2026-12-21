using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Infrastructure;

// Read-only inventory derived from durable inbox records, without a time-window cutoff.
public sealed class RacResearchCustodyIncidentInventory(IDbContextFactory<RacDbContext> factory,Guid streamId,bool resolutionsEnabled=false)
{
    public const int MaxRows=1024;
    public sealed record Incident(Guid CorrelationId,long Sequence,DateTimeOffset ObservedUtc,string ObservedState,
        string Status,int ValidNotices,int ValidReceipts,Guid[] EvidenceIds)
    {
        public string? ResolutionDigest {get;init;}
        public bool HumanReviewRequired=>true;
        public bool TradingAuthorized=>false;
    }
    public sealed record Inventory(string Integrity,Incident[] OpenIncidents,int ValidTransitions)
    {
        public RacResearchCustodyResolutionStore.Resolution[] ResolvedIncidents {get;init;}=[];
        internal Guid? RecoveryId {get;init;}
        public bool TradingAuthorized=>false;
    }

    internal sealed record Transition(Incident Incident,bool Complete,DateTimeOffset ReadyUtc);
    public async Task<Inventory> ReadAsync(DateTimeOffset now,CancellationToken ct)
    {
        if(streamId==Guid.Empty)throw new ArgumentException("Invalid custody stream.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        return await ReadWithinAsync(db,now,ct);
    }

    internal async Task<Inventory> ReadWithinAsync(RacDbContext db,DateTimeOffset now,CancellationToken ct)
    {
        var notices=await db.AgentMessages.AsNoTracking().Where(x=>x.Kind=="CustodyNotice")
            .OrderBy(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(MaxRows+1).ToArrayAsync(ct);
        if(notices.Length>MaxRows)throw new InvalidDataException("Custody incident capacity exceeded.");
        var correlations=notices.Select(x=>x.CorrelationId).Distinct().ToArray();
        var receipts=await db.AgentMessages.AsNoTracking().Where(x=>x.Kind=="CustodyReceipt" && correlations.Contains(x.CorrelationId))
            .Take(MaxRows+1).ToArrayAsync(ct);
        if(receipts.Length>MaxRows)throw new InvalidDataException("Custody receipt capacity exceeded.");
        var incidents=new List<Incident>();
        var transitions=new List<Transition>();
        var sequences=new HashSet<long>();
        bool incomplete=false;
        foreach(var group in notices.GroupBy(x=>x.CorrelationId))
        {
            ct.ThrowIfCancellationRequested();
            var rows=group.ToArray();
            var parsed=new List<(RacAgentMessageRecord Row,RacResearchCustodyNotice Notice,RacAgentMessage ExpectedReceipt)>();
            foreach(var row in rows)
            {
                try
                {
                    if(row.CreatedUtc>now)throw new InvalidDataException();
                    var message=new RacAgentMessage(row.Id,row.CorrelationId,row.Sender,row.Recipient,RacMessageKind.CustodyNotice,row.Content,row.CreatedUtc);
                    var expected=RacResearchCustodyReceipt.FromNotice(message).BuildMessage(now);
                    parsed.Add((row,JsonSerializer.Deserialize<RacResearchCustodyNotice>(row.Content)!,expected));
                }
                catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or InvalidDataException or JsonException)
                {incomplete=true;}
            }
            if(parsed.Count==0)continue;
            var relevant=parsed.Where(x=>x.Notice.StreamId==streamId).ToArray();
            if(relevant.Length==0)continue;
            var notice=relevant[0].Notice;
            bool conflict=!sequences.Add(notice.Sequence) || relevant.Any(x=>x.Notice!=notice) ||
                relevant.Length!=rows.Length || rows.Length!=2 ||
                relevant.Count(x=>x.Row.Recipient=="ana")!=1 || relevant.Count(x=>x.Row.Recipient=="carlos")!=1;
            if(conflict)incomplete=true;
            var ids=relevant.Select(x=>x.Row.Id).ToList();
            var linked=receipts.Where(x=>x.CorrelationId==group.Key).ToArray();
            int validReceipts=0;
            var readyUtc=notice.ObservedUtc;
            foreach(var item in relevant)
            {
                var matching=linked.Where(x=>x.Id==item.ExpectedReceipt.Id).ToArray();
                if(matching.Length==1 && Matches(matching[0],item.ExpectedReceipt,item.Row.CreatedUtc,now))
                {validReceipts++;ids.Add(matching[0].Id);if(matching[0].CreatedUtc>readyUtc)readyUtc=matching[0].CreatedUtc;}
            }
            if(linked.Length!=validReceipts)incomplete=true;
            var complete=!conflict && validReceipts==2 && linked.Length==2;
            var incident=new Incident(group.Key,notice.Sequence,notice.ObservedUtc,notice.State,
                "OPEN_HUMAN_REVIEW",relevant.Length,validReceipts,ids.Distinct().OrderBy(x=>x).ToArray());
            transitions.Add(new(incident,complete,readyUtc));
            if(notice.State!="CONSISTENT" || !complete)incidents.Add(incident);
        }
        var ordered=sequences.OrderBy(x=>x).ToArray();
        if(ordered.Length>0 && ordered[0]!=1)incomplete=true;
        for(int i=1;i<ordered.Length;i++)if(ordered[i]-ordered[i-1]!=1)incomplete=true;
        var inventory=new Inventory(incomplete?"INCOMPLETE":sequences.Count==0?"NO_EVIDENCE":"MATCHED",
            incidents.OrderByDescending(x=>x.Sequence).ThenBy(x=>x.CorrelationId).ToArray(),sequences.Count);
        return resolutionsEnabled?await RacResearchCustodyResolutionStore.ApplyAsync(db,streamId,inventory,transitions,now,ct):inventory;
    }

    private static bool Matches(RacAgentMessageRecord row,RacAgentMessage expected,DateTimeOffset issued,DateTimeOffset now)=>
        row.Id==expected.Id && row.CorrelationId==expected.CorrelationId && row.Sender==expected.Sender &&
        row.Recipient==expected.Recipient && row.Kind==expected.Kind.ToString() && row.Content==expected.Content &&
        row.CreatedUtc>=issued && row.CreatedUtc<=now;
}