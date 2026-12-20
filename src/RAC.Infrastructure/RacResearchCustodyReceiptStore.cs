using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Receipt is a typed AgentMessages row linked to the persisted original by digest and identity.
public sealed class RacResearchCustodyReceiptStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Status(Guid NoticeId,string Recipient,string State,DateTimeOffset? ProcessedUtc)
    {
        public bool HumanReviewRequired=>true;
        public bool TradingAuthorized=>false;
    }

    public async Task<int> ProcessPendingAsync(string recipient,int limit,DateTimeOffset now,CancellationToken ct)
    {
        if(recipient is not ("ana" or "carlos") || limit is <1 or >100)throw new ArgumentException("Invalid custody inbox.");
        await using var db=await factory.CreateDbContextAsync(ct);
        var ids=await db.AgentMessages.AsNoTracking()
            .Where(n=>n.Recipient==recipient && n.Sender=="research-custody-monitor" && n.Kind=="CustodyNotice" &&
                !db.AgentMessages.Any(r=>r.Kind=="CustodyReceipt" && r.Sender=="research-custody-reader" &&
                    r.Recipient==recipient && r.CorrelationId==n.CorrelationId))
            .OrderBy(n=>n.CreatedUtc).ThenBy(n=>n.Id).Select(n=>n.Id).Take(limit).ToArrayAsync(ct);
        int processed=0;
        foreach(var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if(await ConfirmAsync(id,recipient,now,ct))processed++;
        }
        return processed;
    }

    public async Task<bool> ConfirmAsync(Guid noticeId,string recipient,DateTimeOffset now,CancellationToken ct)
    {
        if(noticeId==Guid.Empty || recipient is not ("ana" or "carlos"))throw new ArgumentException("Invalid custody receipt request.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var original=await db.AgentMessages.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==noticeId,ct)
            ??throw new KeyNotFoundException("Notice not found.");
        if(original.Recipient!=recipient)throw new InvalidOperationException("Wrong inbox.");
        var receipt=Expected(original,now);
        var existing=await FindExistingAsync(db,original,receipt,ct);
        if(existing is not null)return false;
        db.AgentMessages.Add(RacAgentMessageStore.Validate(receipt));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<Status?> ReadStatusAsync(Guid noticeId,DateTimeOffset now,CancellationToken ct)
    {
        if(noticeId==Guid.Empty)throw new ArgumentException("Invalid custody notice ID.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var original=await db.AgentMessages.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==noticeId && x.Kind=="CustodyNotice",ct);
        if(original is null)return null;
        var receipt=Expected(original,now);
        var existing=await FindExistingAsync(db,original,receipt,ct);
        return new(noticeId,original.Recipient,existing is null?"PENDING":"TECHNICALLY_READ",existing?.CreatedUtc);
    }

    private static RacAgentMessage Expected(RacAgentMessageRecord original,DateTimeOffset now)
    {
        if(original.Kind!="CustodyNotice" || original.CreatedUtc>now)
            throw new InvalidDataException("Invalid original custody notice.");
        var message=new RacAgentMessage(original.Id,original.CorrelationId,original.Sender,original.Recipient,
            RacMessageKind.CustodyNotice,original.Content,original.CreatedUtc);
        return RacResearchCustodyReceipt.FromNotice(message).BuildMessage(now);
    }

    private static async Task<RacAgentMessageRecord?> FindExistingAsync(RacDbContext db,RacAgentMessageRecord original,
        RacAgentMessage expected,CancellationToken ct)
    {
        var rows=await db.AgentMessages.AsNoTracking().Where(x=>x.Id==expected.Id ||
            (x.Kind=="CustodyReceipt" && x.CorrelationId==original.CorrelationId && x.Recipient==original.Recipient)).Take(2).ToListAsync(ct);
        if(rows.Count==0)return null;
        if(rows.Count!=1)throw new InvalidDataException("Conflicting custody receipts.");
        var row=rows[0];
        if(row.Id!=expected.Id || row.CorrelationId!=expected.CorrelationId || row.Sender!=expected.Sender ||
            row.Recipient!=expected.Recipient || row.Kind!="CustodyReceipt" || row.Content!=expected.Content ||
            row.CreatedUtc<original.CreatedUtc || row.CreatedUtc>expected.CreatedUtc)
            throw new InvalidDataException("Invalid stored custody receipt.");
        return row;
    }
}