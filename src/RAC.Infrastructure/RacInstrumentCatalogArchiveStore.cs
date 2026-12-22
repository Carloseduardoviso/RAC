using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>
/// Explicit, unregistered archive adapter. Caller must supply an authorized database
/// with the reviewed archive schema; this type never creates or migrates a database.
/// </summary>
internal sealed class RacInstrumentCatalogArchiveStore(Func<SqlConnection> connectionFactory)
{
    public sealed record Receipt(long ReceiptId, string RevisionSha256, DateTimeOffset RecordedUtc, bool Inserted);
    public sealed record Snapshot(long RecordedThroughId, RacInstrumentCatalogSnapshot Catalog, string EvidenceSha256)
    {
        public bool TradingAuthorized => false;
    }

    private sealed record Stored(long ReceiptId, string RevisionSha256, DateTimeOffset RecordedUtc,
        RacInstrumentRevision Revision);
    private const int MaxKnownRevisions = 10000;
    private const int MaxPayloadCharacters = 4000;
    private const string Columns = "ReceiptId, RevisionSha256, Market, Symbol, Version, AvailableUtc, RecordedUtc, RevisionJson";

    public async Task<Receipt> AppendAsync(RacInstrumentRevision revision, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var normalized = Normalize(revision);
        string digest = Digest(normalized);
        string payload = JsonSerializer.Serialize(normalized);
        if (payload.Length > MaxPayloadCharacters)
            throw new ArgumentException("Instrument revision payload exceeds archive limits.", nameof(revision));

        await using var connection = connectionFactory();
        await connection.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        // Every store append holds the same transaction-owned DB-scoped lock until
        // commit. A larger committed receipt cannot overtake an earlier uncommitted
        // insert. Direct SQL writers are not authenticated or protected by this lock.
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                DECLARE @result int;
                EXEC @result=sys.sp_getapplock @Resource=N'RAC_INSTRUMENT_ARCHIVE_V1_APPEND',
                    @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=15000;
                SELECT @result;
                """;
            if (await command.ExecuteScalarAsync(ct) is not int result || result < 0)
                throw new InvalidOperationException("Could not serialize instrument archive append.");
        }

        var prior = await FindAsync(connection, transaction, digest, ct);
        if (prior is not null)
        {
            if (prior.Revision != normalized)
                throw new InvalidDataException("Instrument archive digest conflicts with revision.");
            await transaction.CommitAsync(ct);
            return new(prior.ReceiptId, prior.RevisionSha256, prior.RecordedUtc, false);
        }
        var recordedUtc = await DatabaseUtcAsync(connection, transaction, ct);
        if (normalized.AvailableUtc > recordedUtc)
            throw new ArgumentException("Instrument source availability is in the future.", nameof(revision));

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO rac_catalog.InstrumentRevisions
                (RevisionSha256, Market, Symbol, Version, AvailableUtc, RecordedUtc, RevisionJson)
                VALUES(@digest,@market,@symbol,@version,@available,@recorded,@json);
                """;
            command.Parameters.Add("@digest", SqlDbType.Char, 64).Value = digest;
            command.Parameters.Add("@market", SqlDbType.VarChar, 32).Value = normalized.Identity.Market;
            command.Parameters.Add("@symbol", SqlDbType.VarChar, 32).Value = normalized.Identity.Symbol;
            command.Parameters.Add("@version", SqlDbType.BigInt).Value = normalized.Version;
            AddTime(command, "@available", normalized.AvailableUtc);
            AddTime(command, "@recorded", recordedUtc);
            command.Parameters.Add("@json", SqlDbType.NVarChar, MaxPayloadCharacters).Value = payload;
            if (await command.ExecuteNonQueryAsync(ct) != 1)
                throw new InvalidOperationException("Instrument archive append did not insert exactly one revision.");
        }

        var saved = await FindAsync(connection, transaction, digest, ct)
            ?? throw new InvalidDataException("Instrument archive receipt is missing after append.");
        await transaction.CommitAsync(ct);
        return new(saved.ReceiptId, saved.RevisionSha256, saved.RecordedUtc, true);
    }

    public async Task<long> CaptureWatermarkAsync(CancellationToken ct)
    {
        await using var connection = connectionFactory();
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(ReceiptId),CONVERT(bigint,0)) FROM rac_catalog.InstrumentRevisions";
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    public async Task<Snapshot> ReadAsync(DateTimeOffset sourceAsOfUtc, long recordedThroughId,
        TimeSpan maxEvidenceAge, CancellationToken ct)
    {
        if (sourceAsOfUtc == default || recordedThroughId < 0 ||
            maxEvidenceAge <= TimeSpan.Zero || maxEvidenceAge > TimeSpan.FromDays(365))
            throw new ArgumentException("Invalid instrument archive query boundary.");
        sourceAsOfUtc = sourceAsOfUtc.ToUniversalTime();

        await using var connection = connectionFactory();
        await connection.OpenAsync(ct);
        if (sourceAsOfUtc > await DatabaseUtcAsync(connection, null, ct))
            throw new ArgumentException("Instrument archive query source date is in the future.");
        if (recordedThroughId > 0)
        {
            await using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT 1 FROM rac_catalog.InstrumentRevisions WHERE ReceiptId=@watermark";
            exists.Parameters.Add("@watermark", SqlDbType.BigInt).Value = recordedThroughId;
            if (await exists.ExecuteScalarAsync(ct) is null)
                throw new ArgumentException("Unknown instrument archive receipt watermark.");
        }

        var selected = new List<Stored>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT TOP (10001) " + Columns +
                " FROM rac_catalog.InstrumentRevisions WHERE ReceiptId<=@watermark AND AvailableUtc<=@asOf ORDER BY ReceiptId";
            command.Parameters.Add("@watermark", SqlDbType.BigInt).Value = recordedThroughId;
            AddTime(command, "@asOf", sourceAsOfUtc);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (selected.Count >= MaxKnownRevisions)
                    throw new InvalidDataException("Instrument archive query exceeds the catalogue boundary.");
                selected.Add(ReadStored(reader));
            }
        }

        var catalog = RacInstrumentCatalog.Build(selected.Select(s => s.Revision).ToArray(),
            sourceAsOfUtc, maxEvidenceAge);
        string archiveDigest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_INSTRUMENT_ARCHIVE_SNAPSHOT_V1", RecordedThroughId = recordedThroughId,
            SourceAsOfUtc = sourceAsOfUtc, CatalogSha256 = catalog.EvidenceSha256,
            Receipts = selected.Select(s => new { s.ReceiptId, s.RevisionSha256, s.RecordedUtc }).ToArray()
        })));
        return new(recordedThroughId, catalog, archiveDigest);
    }

    private static async Task<Stored?> FindAsync(SqlConnection connection, SqlTransaction transaction,
        string digest, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT " + Columns + " FROM rac_catalog.InstrumentRevisions WHERE RevisionSha256=@digest";
        command.Parameters.Add("@digest", SqlDbType.Char, 64).Value = digest;
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadStored(reader) : null;
    }

    private static Stored ReadStored(SqlDataReader reader)
    {
        long id = reader.GetInt64(0);
        string digest = reader.GetString(1);
        string market = reader.GetString(2);
        string symbol = reader.GetString(3);
        long version = reader.GetInt64(4);
        var available = reader.GetFieldValue<DateTimeOffset>(5).ToUniversalTime();
        var recorded = reader.GetFieldValue<DateTimeOffset>(6).ToUniversalTime();
        string json = reader.GetString(7);
        try
        {
            if (id <= 0 || recorded < available || json.Length > MaxPayloadCharacters)
                throw new InvalidDataException("Instrument archive receipt is inconsistent.");
            var revision = Normalize(JsonSerializer.Deserialize<RacInstrumentRevision>(json)
                ?? throw new InvalidDataException("Instrument archive payload is missing."));
            if (revision.Identity is null || revision.Identity.Market != market ||
                revision.Identity.Symbol != symbol || revision.Version != version ||
                revision.AvailableUtc != available || Digest(revision) != digest)
                throw new InvalidDataException("Instrument archive payload does not match receipt.");
            return new(id, digest, recorded, revision);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Instrument archive revision payload failed validation.", ex);
        }
    }

    private static RacInstrumentRevision Normalize(RacInstrumentRevision revision) => revision with
    {
        ObservedUtc = revision.ObservedUtc.ToUniversalTime(),
        AvailableUtc = revision.AvailableUtc.ToUniversalTime(),
        EffectiveFromUtc = revision.EffectiveFromUtc.ToUniversalTime(),
        EffectiveUntilUtc = revision.EffectiveUntilUtc?.ToUniversalTime()
    };

    // A one-revision catalogue digest at its declared availability validates the
    // entire revision even if not effective then, and canonicalizes numeric scale.
    private static string Digest(RacInstrumentRevision revision) =>
        RacInstrumentCatalog.Build([revision], revision.AvailableUtc, TimeSpan.FromDays(365)).EvidenceSha256;

    private static async Task<DateTimeOffset> DatabaseUtcAsync(SqlConnection connection,
        SqlTransaction? transaction, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')";
        return ((DateTimeOffset)(await command.ExecuteScalarAsync(ct))!).ToUniversalTime();
    }

    private static void AddTime(SqlCommand command, string name, DateTimeOffset value)
    {
        var parameter = command.Parameters.Add(name, SqlDbType.DateTimeOffset);
        parameter.Scale = 7;
        parameter.Value = value;
    }
}
