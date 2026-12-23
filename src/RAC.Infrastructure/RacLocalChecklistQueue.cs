using System.Data;
using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Durable metadata for the fixed local checklist protocol only. No prompt, model call,
/// organizational message, activation or financial effect. Caller authorization/receipt custody
/// must be supplied separately before operational adoption.</summary>
public sealed class RacLocalChecklistQueue(IDbContextFactory<RacDbContext> factory, TimeProvider? clock = null)
{
    public const int MaxActiveJobs = 100;
    private const string Service = "local-ai-checklist-v1";
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    public sealed record Enqueued(string KeySha256, RacTaskStatus Status, bool Created)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }
    public sealed record Claimed(string KeySha256, string RequestSha256, Guid LeaseId, DateTimeOffset LeaseUntilUtc, int Attempts)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }
    public sealed record Completed(string KeySha256, RacTaskStatus Status, string ReceiptSha256)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public Task<Enqueued> EnqueueAsync(string keySha256, string requestSha256, CancellationToken ct)
    {
        Digest(keySha256); Digest(requestSha256);
        return InTransaction(async (db, now) =>
        {
            var row = await Find(db, keySha256, ct);
            if (row is not null)
            {
                if (row.RequestSha256 != requestSha256) throw new InvalidOperationException("Conflicting checklist request.");
                RequireTime(row, now);
                return new Enqueued(keySha256, row.Status, false);
            }
            if (await db.Set<RacLocalChecklistJobRecord>().CountAsync(x => x.Status == RacTaskStatus.Pending || x.Status == RacTaskStatus.Running, ct) >= MaxActiveJobs)
                throw new InvalidOperationException("Checklist queue capacity reached.");
            db.Set<RacLocalChecklistJobRecord>().Add(new()
            {
                KeySha256 = keySha256, RequestSha256 = requestSha256, CreatedUtc = now,
                UpdatedUtc = now, Status = RacTaskStatus.Pending
            });
            await SaveOne(db, ct);
            return new Enqueued(keySha256, RacTaskStatus.Pending, true);
        }, ct);
    }

    public Task<Claimed?> ClaimAsync(string keySha256, CancellationToken ct)
    {
        Digest(keySha256);
        return InTransaction<Claimed?>(async (db, now) =>
        {
            var row = await Find(db, keySha256, ct);
            if (row is null) return null;
            RequireTime(row, now);
            if (row.Status != RacTaskStatus.Pending) return null;
            Apply(row, RacTaskLifecycle.Start(Map(row), Service, now));
            await SaveOne(db, ct);
            return new Claimed(keySha256, row.RequestSha256, row.LeaseId!.Value, row.LeaseUntilUtc!.Value, row.Attempts);
        }, ct);
    }

    public Task<bool> RenewAsync(string keySha256, Guid leaseId, CancellationToken ct)
    {
        Digest(keySha256);
        return InTransaction(async (db, now) =>
        {
            var row = await Find(db, keySha256, ct);
            if (row is null || leaseId == Guid.Empty || now < row.UpdatedUtc) return false;
            RacAgentTask renewed;
            try { renewed = RacTaskLifecycle.Renew(Map(row), Service, leaseId, now); }
            catch (InvalidOperationException) { return false; }
            // Generic lifecycle preserves original UpdatedUtc on renewal; this service
            // advances its own mutation timestamp to fence regressing clocks.
            Apply(row, renewed with { UpdatedUtc = now });
            await SaveOne(db, ct);
            return true;
        }, ct);
    }

    public Task<Completed> CompleteAsync(string keySha256, Guid leaseId, string receiptSha256, CancellationToken ct)
    {
        Digest(keySha256); Digest(receiptSha256);
        return InTransaction(async (db, now) =>
        {
            var row = await Find(db, keySha256, ct) ?? throw new InvalidOperationException("Unknown checklist job.");
            RequireTime(row, now);
            if (row.Status == RacTaskStatus.Completed)
            {
                if (row.CompletionLeaseId != leaseId || row.ReceiptSha256 != receiptSha256)
                    throw new InvalidOperationException("Conflicting checklist receipt.");
                return new Completed(keySha256, row.Status, receiptSha256);
            }
            if (leaseId == Guid.Empty) throw new InvalidOperationException("Invalid checklist lease.");
            Apply(row, RacTaskLifecycle.Finish(Map(row), Service, leaseId, true, now));
            row.CompletionLeaseId = leaseId;
            row.ReceiptSha256 = receiptSha256;
            await SaveOne(db, ct);
            return new Completed(keySha256, row.Status, receiptSha256);
        }, ct);
    }

    public Task<int> RecoverExpiredAsync(CancellationToken ct) =>
        InTransaction(async (db, now) =>
        {
            var rows = await db.Set<RacLocalChecklistJobRecord>()
                .Where(x => x.Status == RacTaskStatus.Running && x.LeaseUntilUtc <= now)
                .OrderBy(x => x.LeaseUntilUtc).ThenBy(x => x.KeySha256).Take(MaxActiveJobs).ToArrayAsync(ct);
            foreach (var row in rows)
            {
                RequireTime(row, now);
                Apply(row, RacTaskLifecycle.RecoverExpired(Map(row), now));
            }
            if (rows.Length > 0 && await db.SaveChangesAsync(ct) != rows.Length)
                throw new InvalidOperationException("Unexpected recovery write count.");
            return rows.Length;
        }, ct);

    private async Task<T> InTransaction<T>(Func<RacDbContext, DateTimeOffset, Task<T>> action, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction is not null || db.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("A fresh dedicated SQL Server context is required.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Coarse service-local lock serializes the capacity predicate and all claims
        // before rowversion CAS. Bounded wait; never blocks organizational queues.
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource=N'RAC_LOCAL_CHECKLIST_QUEUE_V1',
                @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000;
            IF @result < 0 THROW 51052, 'Checklist queue lock unavailable', 1;
            """, ct);
        var now = time.GetUtcNow().ToUniversalTime();
        if (now == default || now > DateTimeOffset.MaxValue.AddMinutes(-5))
            throw new InvalidOperationException("Invalid checklist clock.");
        var result = await action(db, now);
        ct.ThrowIfCancellationRequested();
        // An ambiguous SQL commit outcome may be retried only via exact replay.
        await tx.CommitAsync(CancellationToken.None);
        return result;
    }

    private static async Task SaveOne(RacDbContext db, CancellationToken ct)
    {
        if (await db.SaveChangesAsync(ct) != 1) throw new InvalidOperationException("Unexpected checklist write count.");
    }

    private static async Task<RacLocalChecklistJobRecord?> Find(RacDbContext db, string key, CancellationToken ct)
    {
        var row = await db.Set<RacLocalChecklistJobRecord>().SingleOrDefaultAsync(x => x.KeySha256 == key, ct);
        if (row is not null && row.KeySha256 != key)
            throw new InvalidOperationException("Checklist key identity mismatch.");
        return row;
    }

    private static void RequireTime(RacLocalChecklistJobRecord row, DateTimeOffset now)
    {
        if (now < row.UpdatedUtc) throw new InvalidOperationException("Regressing checklist clock.");
    }

    private static RacAgentTask Map(RacLocalChecklistJobRecord row) =>
        new(new Guid(Convert.FromHexString(row.KeySha256).AsSpan(0, 16)), Service, Service, Service,
            row.Status, row.Attempts, row.UpdatedUtc, row.LeaseId, row.LeaseUntilUtc);

    private static void Apply(RacLocalChecklistJobRecord row, RacAgentTask task)
    {
        row.Status = task.Status; row.Attempts = task.Attempts; row.UpdatedUtc = task.UpdatedUtc;
        row.LeaseId = task.LeaseId; row.LeaseUntilUtc = task.LeaseUntilUtc;
    }

    private static void Digest(string value)
    {
        if (value is null || value.Length != 64 || value.Any(c => c is not (>= '0' and <= '9' or >= 'A' and <= 'F')))
            throw new ArgumentException("Canonical SHA-256 digest required.");
    }
}
