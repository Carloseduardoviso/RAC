using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using static RAC.Api.Security.RacIsolatedDelegationRehearsal;

namespace RAC.Api.Security;

/// <summary>
/// Single aggregate in a dedicated synthetic LocalDB fixture. No DI, HTTP,
/// operational executor registration, real credentials, grants or migrations.
/// The journal digest detects inconsistent fixture data, not authenticated custody.
/// </summary>
public sealed class RacIsolatedDelegationSqlJournal
{
    private readonly string database;
    public RacIsolatedDelegationSqlJournal(Guid fixtureId)
    {
        if (fixtureId == Guid.Empty) throw new ArgumentException("Fixture ID required.", nameof(fixtureId));
        database = "RAC_DELEGATION_REHEARSAL_" + fixtureId.ToString("N");
    }

    private string ConnectionString => new SqlConnectionStringBuilder
    {
        DataSource = @"(localdb)\MSSQLLocalDB",
        InitialCatalog = database, IntegratedSecurity = true, Pooling = false,
        TrustServerCertificate = true, ConnectTimeout = 10
    }.ConnectionString;

    private sealed record Envelope(Command Command, DateTimeOffset At);
    private static readonly string EmptyHead = new('0', 64);
    private static string Digest(string previous, string payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(previous + ":" + payload))).ToLowerInvariant();

    private sealed record JournalResult(Outcome Outcome, RacIsolatedDelegationReviewExecutor.Result? Review);

    public async Task<Outcome> ApplyAsync(Command? command, DateTimeOffset now, CancellationToken ct = default) =>
        (await ExecuteAsync(command, null, now, true, null, ct)).Outcome;

    public async Task<Outcome> InspectAsync(TaskProof? proof, DateTimeOffset now, CancellationToken ct = default) =>
        (await ExecuteAsync(null, proof, now, false, null, ct)).Outcome;

    internal async Task<RacIsolatedDelegationReviewExecutor.Result> ReviewAsync(
        RacIsolatedDelegationReviewExecutor.Request request, DateTimeOffset now, CancellationToken ct) =>
        (await ExecuteAsync(null, request.Proof, now, false, request, ct)).Review
            ?? throw Inconsistent();

    private static SqlCommand Sql(SqlConnection connection, SqlTransaction tx, string sql) =>
        new(sql, connection, tx) { CommandTimeout = 15 };

    private static InvalidOperationException Inconsistent() =>
        new("Inconsistent isolated delegation journal.");

    private async Task<JournalResult> ExecuteAsync(Command? command, TaskProof? proof, DateTimeOffset now,
        bool apply, RacIsolatedDelegationReviewExecutor.Request? review, CancellationToken ct)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(ct);
        if (!string.Equals(connection.Database, database, StringComparison.Ordinal))
            throw Inconsistent();
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await using (var guard = Sql(connection, tx,
            "IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> @db THROW 51000,'Wrong fixture',1; " +
            "DECLARE @r int; EXEC @r=sp_getapplock @Resource='RAC_DELEGATION_REHEARSAL_V1'," +
            "@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000; " +
            "IF @r<0 THROW 51001,'Fixture lock unavailable',1;"))
        {
            guard.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = database;
            await guard.ExecuteNonQueryAsync(ct);
        }

        int count;
        string expectedHead;
        DateTimeOffset? clock;
        await using (var read = Sql(connection, tx,
            "SELECT Version, HeadDigest, ObservedUtc FROM dbo.DelegationRehearsalHead WHERE Id=1"))
        await using (var rows = await read.ExecuteReaderAsync(ct))
        {
            if (!await rows.ReadAsync(ct)) throw Inconsistent();
            count = rows.GetInt32(0);
            expectedHead = rows.GetString(1);
            clock = rows.IsDBNull(2) ? null : rows.GetFieldValue<DateTimeOffset>(2);
            if (await rows.ReadAsync(ct) || count is < 0 or > 5 ||
                (clock.HasValue && !ValidClock(clock.Value)) || (count > 0 && clock is null))
                throw Inconsistent();
        }

        var machine = new RacIsolatedDelegationRehearsal();
        var head = EmptyHead;
        int actual = 0;
        await using (var read = Sql(connection, tx,
            "SELECT TOP (6) Version, EventId, Payload, Digest FROM dbo.DelegationRehearsalJournal ORDER BY Version"))
        await using (var rows = await read.ExecuteReaderAsync(ct))
        {
            while (await rows.ReadAsync(ct))
            {
                if (++actual > count || rows.GetInt32(0) != actual) throw Inconsistent();
                var payload = rows.GetString(2);
                if (payload.Length is < 1 or > 4000) throw Inconsistent();
                Envelope? envelope;
                try { envelope = JsonSerializer.Deserialize<Envelope>(payload); }
                catch (JsonException) { throw Inconsistent(); }
                if (envelope?.Command is null || envelope.Command.EventId != rows.GetGuid(1) ||
                    envelope.Command.ExpectedVersion != actual - 1 || !ValidClock(envelope.At) ||
                    clock is null || envelope.At > clock || JsonSerializer.Serialize(envelope) != payload)
                    throw Inconsistent();
                head = Digest(head, payload);
                if (head != rows.GetString(3)) throw Inconsistent();
                var recovered = machine.Apply(envelope.Command, envelope.At);
                if (!recovered.Accepted || recovered.Replay || recovered.Version != actual)
                    throw Inconsistent();
            }
        }
        if (actual != count || expectedHead != head) throw Inconsistent();
        // Preserve the clock floor even when the most recent call was rejected
        // or read-only. No synthetic eligibility survives a backward clock.
        if (clock.HasValue) machine.Inspect(null, clock.Value);

        var outcome = apply ? machine.Apply(command, now) : machine.Inspect(proof, now);
        if (apply && outcome.Accepted)
        {
            if (command is null || outcome.Replay || outcome.Version != count + 1 || count >= 5)
                throw Inconsistent();
            var payload = JsonSerializer.Serialize(new Envelope(command, now));
            if (payload.Length > 4000) throw Inconsistent();
            head = Digest(head, payload);
            await using var append = Sql(connection, tx,
                "INSERT dbo.DelegationRehearsalJournal(Version, EventId, Payload, Digest) VALUES(@v,@event,@payload,@digest)");
            append.Parameters.Add("@v", SqlDbType.Int).Value = ++count;
            append.Parameters.Add("@event", SqlDbType.UniqueIdentifier).Value = command.EventId;
            append.Parameters.Add("@payload", SqlDbType.NVarChar, 4000).Value = payload;
            append.Parameters.Add("@digest", SqlDbType.Char, 64).Value = head;
            if (await append.ExecuteNonQueryAsync(ct) != 1) throw Inconsistent();
        }

        RacIsolatedDelegationReviewExecutor.Result? reviewResult = null;
        if (review is not null)
            reviewResult = await RacIsolatedDelegationReviewExecutor.ReviewWithinTransactionAsync(
                connection, tx, review, outcome, now, ct);

        if (ValidClock(now) && (!clock.HasValue || now >= clock.Value))
        {
            await using var update = Sql(connection, tx,
                "UPDATE dbo.DelegationRehearsalHead SET Version=@v, HeadDigest=@digest, ObservedUtc=@now WHERE Id=1");
            update.Parameters.Add("@v", SqlDbType.Int).Value = count;
            update.Parameters.Add("@digest", SqlDbType.Char, 64).Value = head;
            update.Parameters.Add("@now", SqlDbType.DateTimeOffset).Value = now;
            if (await update.ExecuteNonQueryAsync(ct) != 1) throw Inconsistent();
        }
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return new(outcome, reviewResult);
    }

    private static bool ValidClock(DateTimeOffset value) =>
        value.Offset == TimeSpan.Zero && value != DateTimeOffset.MinValue && value != DateTimeOffset.MaxValue;
}
