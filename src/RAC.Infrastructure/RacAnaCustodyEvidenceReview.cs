using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Infrastructure;

// Consultative reconciliation only. No trust promotion, independent review or execution authority.
public sealed class RacAnaCustodyEvidenceReview(IDbContextFactory<RacDbContext> factory,Guid streamId,
    Func<RacAnaCustodyEvidenceReview.Anchor?> readAnchor,RacResearchCustodyIncidentInventory? incidents=null)
{
    public sealed record Anchor(long Sequence,DateTimeOffset ObservedUtc,string State,DateTimeOffset CheckedUtc);
    private const int MaxNotices=256;

    public async Task<RacAnaAdvisoryResult> ReviewAsync(RacAnaAdvisoryResult input,DateTimeOffset now,TimeSpan maxAge,CancellationToken ct)
    {
        if(maxAge<=TimeSpan.Zero || maxAge>TimeSpan.FromDays(1) || streamId==Guid.Empty)
            throw new ArgumentException("Invalid custody advisory window or stream.");
        var findings=new HashSet<string>(StringComparer.Ordinal){"CUSTODY:HUMAN_REVIEW_REQUIRED"};
        var evidence=new HashSet<Guid>();
        bool risk=false;
        void Finding(string reason){findings.Add("CUSTODY:"+reason);risk=true;}
        RacAnaAdvisoryResult Finish()=>input with
        {
            Status=risk?"RISK_REVIEW_REQUIRED":input.Status,
            Reasons=Array.AsReadOnly(input.Reasons.Concat(findings).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray()),
            EvidenceIds=Array.AsReadOnly(input.EvidenceIds.Concat(evidence).Distinct().OrderBy(x=>x).ToArray())
        };
        try
        {
            if(incidents is not null)
            {
                var inventory=await incidents.ReadAsync(now,ct);
                if(inventory.Integrity!="MATCHED")Finding("HISTORICAL_INTEGRITY_INCOMPLETE");
                if(inventory.OpenIncidents.Length>0)
                {
                    Finding("OPEN_HISTORICAL_INCIDENTS");
                    findings.Add("CUSTODY:OPEN_INCIDENT_COUNT:"+inventory.OpenIncidents.Length);
                    foreach(var item in inventory.OpenIncidents)
                        foreach(var id in item.EvidenceIds)evidence.Add(id);
                }
            }
            var anchor=readAnchor();
            if(anchor is null || anchor.Sequence<1 || anchor.ObservedUtc.Offset!=TimeSpan.Zero ||
                anchor.CheckedUtc>now || anchor.CheckedUtc<now-maxAge || anchor.ObservedUtc>anchor.CheckedUtc ||
                anchor.State is not ("CONSISTENT" or "EMPTY_UNVERIFIED" or "UNAVAILABLE"))
            {Finding("CURRENT_MONITOR_UNAVAILABLE");return Finish();}
            if(anchor.State!="CONSISTENT")Finding("CURRENT_"+anchor.State);
            var expectedAnchor=new RacResearchCustodyNotice(streamId,anchor.Sequence,anchor.ObservedUtc,anchor.State).BuildMessage("ana");
            var since=now-maxAge;
            await using var db=await factory.CreateDbContextAsync(ct);
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            var rows=await db.AgentMessages.AsNoTracking()
                .Where(x=>x.Kind=="CustodyNotice" && (x.CreatedUtc>=since || x.CorrelationId==expectedAnchor.CorrelationId))
                .OrderBy(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(MaxNotices+1).ToArrayAsync(ct);
            if(rows.Length>MaxNotices){Finding("NOTICE_CAPACITY_EXCEEDED");return Finish();}
            if(!rows.Any(x=>x.CorrelationId==expectedAnchor.CorrelationId))
                Finding("CURRENT_TRANSITION_NOT_DELIVERED");
            var correlations=rows.Select(x=>x.CorrelationId).Distinct().ToArray();
            var receipts=await db.AgentMessages.AsNoTracking().Where(x=>x.Kind=="CustodyReceipt" && correlations.Contains(x.CorrelationId))
                .Take(MaxNotices+1).ToArrayAsync(ct);
            if(receipts.Length>MaxNotices){Finding("RECEIPT_CAPACITY_EXCEEDED");return Finish();}
            var sequences=new HashSet<long>();
            foreach(var group in rows.GroupBy(x=>x.CorrelationId))
            {
                ct.ThrowIfCancellationRequested();
                var pair=group.ToArray();
                if(pair.Length!=2 || pair.Count(x=>x.Recipient=="ana")!=1 || pair.Count(x=>x.Recipient=="carlos")!=1 ||
                    pair[0].Content!=pair[1].Content)
                {Finding("INCOMPLETE_OR_CONFLICTING_NOTICE_PAIR");continue;}
                try
                {
                    var payload=JsonSerializer.Deserialize<RacResearchCustodyNotice>(pair[0].Content);
                    if(payload is null || payload.StreamId!=streamId || !sequences.Add(payload.Sequence) ||
                        payload.Sequence>anchor.Sequence || payload.ObservedUtc>now ||
                        (payload.Sequence==anchor.Sequence && group.Key!=expectedAnchor.CorrelationId))
                    {Finding("NOTICE_STREAM_OR_SEQUENCE_CONFLICT");continue;}
                    var expected=pair.Select(row=>RacResearchCustodyReceipt.FromNotice(new(row.Id,row.CorrelationId,row.Sender,row.Recipient,
                        RacMessageKind.CustodyNotice,row.Content,row.CreatedUtc)).BuildMessage(now)).ToArray();
                    foreach(var row in pair)evidence.Add(row.Id);
                    if(payload.State!="CONSISTENT")Finding("RECENT_"+payload.State);
                    var linked=receipts.Where(x=>x.CorrelationId==group.Key).ToArray();
                    if(linked.Length>2 || linked.Any(x=>!expected.Any(e=>e.Id==x.Id)))
                    {Finding("INVALID_RECEIPT");continue;}
                    foreach(var receipt in expected)
                    {
                        var matches=linked.Where(x=>x.Id==receipt.Id).ToArray();
                        var origin=pair.Single(x=>x.Recipient==receipt.Recipient);
                        if(matches.Length==0){Finding("TECHNICAL_RECEIPT_PENDING");continue;}
                        if(matches.Length!=1 || !Matches(matches[0],receipt,origin.CreatedUtc,now))
                        {Finding("INVALID_RECEIPT");continue;}
                        evidence.Add(matches[0].Id);
                    }
                }
                catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or JsonException)
                {Finding("INVALID_NOTICE");}
            }
            if(!sequences.Contains(anchor.Sequence))Finding("CURRENT_TRANSITION_NOT_VERIFIED");
            var ordered=sequences.OrderBy(x=>x).ToArray();
            for(int i=1;i<ordered.Length;i++)
                if(ordered[i]-ordered[i-1]!=1)Finding("NOTICE_SEQUENCE_GAP");
            // Fresh monitor + current pair + both receipts are still technical evidence only.
            if(!risk)findings.Add("CUSTODY:TECHNICAL_EVIDENCE_MATCHED");
            return Finish();
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){Finding("RECONCILIATION_UNAVAILABLE");return Finish();}
    }

    private static bool Matches(RacAgentMessageRecord row,RacAgentMessage expected,DateTimeOffset issued,DateTimeOffset now)=>
        row.Id==expected.Id && row.CorrelationId==expected.CorrelationId && row.Sender==expected.Sender &&
        row.Recipient==expected.Recipient && row.Kind==expected.Kind.ToString() && row.Content==expected.Content &&
        row.CreatedUtc>=issued && row.CreatedUtc<=now;
}