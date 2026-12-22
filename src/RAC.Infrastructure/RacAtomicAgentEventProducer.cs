using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;
using RAC.Domain;
using static RAC.Application.RacAgentEventOutbox;

namespace RAC.Infrastructure;

/// <summary>
/// Isolated producer adapter for existing advisory reports. Declared producer
/// identity and route checks are not authentication. No transport or business
/// effect is authorized. The factory must return a fresh dedicated SQL context.
/// </summary>
public sealed class RacAtomicAgentEventProducer(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Result(bool Created,Guid MessageId,long OutboxRevision)
    {
        public bool DeliveryAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Result> PublishAsync(string producerId,RacVersionedAgentEvent.Envelope envelope,
        DateTimeOffset now,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var message=RacVersionedAgentEvent.Validate(envelope);
        if(message.Kind!=RacMessageKind.Report||producerId!=message.Sender)
            throw new ArgumentException("Only a declared sender's advisory Report is accepted.");
        var row=RacAgentMessageStore.Validate(message);
        var empty=Create(envelope);

        await using var db=await factory.CreateDbContextAsync(ct);
        if(db.Database.ProviderName!="Microsoft.EntityFrameworkCore.SqlServer"||
            db.Database.GetDbConnection() is not SqlConnection connection||
            db.Database.CurrentTransaction is not null||db.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("A fresh dedicated SQL Server context is required.");

        // Lock order: stream first, then deterministic AgentMessages primary
        // key. Same-stream concurrent exact producers serialize on the
        // checkpoint key range. Legacy writers are not silently adopted.
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(tx.GetDbTransaction() is not SqlTransaction sqlTx)
            throw new InvalidOperationException("SQL Server transaction required.");
        var store=new RacSqlAgentEventOutboxStore(connection,sqlTx);
        State previous;
        try {previous=store.Read(empty.Key);}
        catch(KeyNotFoundException){previous=empty;}
        ct.ThrowIfCancellationRequested();
        var next=Enqueue(previous,envelope,now);
        await RequireHistoryAsync(db,previous,ct);
        var existing=await db.AgentMessages.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==row.Id,ct);

        if(ReferenceEquals(previous,next))
        {
            // Exact stream replay is idempotent only if the message row is
            // also present and equal. Preserve existing lease/receipt/state.
            if(existing is null||!Same(existing,row))
                throw new InvalidOperationException("Outbox replay does not match committed message history.");
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(CancellationToken.None);
            return new(false,row.Id,previous.Revision);
        }

        if(existing is not null)
            throw new InvalidOperationException("Existing message is outside the committed outbox sequence.");
        db.AgentMessages.Add(row);
        if(await db.SaveChangesAsync(ct)!=1)
            throw new InvalidOperationException("Expected exactly one message row.");
        ct.ThrowIfCancellationRequested();
        if(!store.TryCommit(previous.Revision,next))
            throw new InvalidOperationException("Outbox revision changed during atomic publish.");
        ct.ThrowIfCancellationRequested();

        // Do not cancel a commit in flight solely because the caller canceled;
        // a transport/DB failure can still leave outcome uncertain. An exact
        // subsequent replay reconciles only if both persisted records agree.
        await tx.CommitAsync(CancellationToken.None);
        return new(true,row.Id,next.Revision);
        // Disposing an uncommitted owned transaction rolls back both writes.
    }

    // Verify every committed event in the bounded stream, not just the one
    // requested now. An absent/wrong earlier AgentMessages row must not be
    // concealed by appending a new checkpoint or returning replay success.
    private static async Task RequireHistoryAsync(RacDbContext db,State checkpoint,CancellationToken ct)
    {
        if(checkpoint.Entries.Count==0)return;
        if(checkpoint.Entries.Count>MaxEntries)throw new InvalidOperationException("Outbox history exceeds capacity.");
        var expected=checkpoint.Entries.Select(entry=>RacAgentMessageStore.Validate(entry.Event.Message))
            .ToDictionary(row=>row.Id);
        var ids=expected.Keys.ToArray();
        var rows=await db.AgentMessages.AsNoTracking().Where(row=>ids.Contains(row.Id)).ToArrayAsync(ct);
        if(rows.Length!=expected.Count||rows.Any(row=>!expected.TryGetValue(row.Id,out var prior)||!Same(row,prior)))
            throw new InvalidOperationException("Outbox checkpoint has missing or divergent committed message history.");
    }
    private static bool Same(RacAgentMessageRecord a,RacAgentMessageRecord b)=>
        a.Id==b.Id&&a.CorrelationId==b.CorrelationId&&a.Sender==b.Sender&&a.Recipient==b.Recipient&&
        a.Kind==b.Kind&&a.Content==b.Content&&a.CreatedUtc.EqualsExact(b.CreatedUtc);
}
