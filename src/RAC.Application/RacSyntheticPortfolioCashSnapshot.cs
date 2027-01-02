using System.Security.Cryptography;
using System.Text.Json;
using Review = RAC.Application.RacSyntheticPortfolioCashReview;

namespace RAC.Application;

/// <summary>
/// Portable, bounded snapshot of fictional catalogue history, account assignments and
/// statement fixtures. Replays the existing reconciliation on restore. Hashes detect
/// corruption, not authenticity; this does not provide operational custody or authority.
/// </summary>
public sealed class RacSyntheticPortfolioCashSnapshot
{
    private const int MaxBytes=8*1024*1024;
    private const int MaxFixtureChars=1_000_000;
    private const int MaxAccounts=100;
    private const string Schema="RAC_SYNTHETIC_PORTFOLIO_CASH_SNAPSHOT_V1";
    private sealed record Payload(string Schema,DateOnly Start,DateOnly End,byte[] RegistryHistory,
        Review.ExpectedAccount[] Accounts,string[] Statements,string ReviewSha256);
    private sealed record Envelope(Payload Content,string SnapshotSha256);
    private readonly byte[] _bytes;
    public string SnapshotSha256 { get; }
    public Review.Report Report { get; }

    private RacSyntheticPortfolioCashSnapshot(byte[] bytes,string sha,Review.Report report)
        =>(_bytes,SnapshotSha256,Report)=(bytes,sha,report);

    public static RacSyntheticPortfolioCashSnapshot Create(RacSyntheticPortfolioRegistry registry,DateOnly start,
        DateOnly end,IReadOnlyList<Review.ExpectedAccount> accounts,IReadOnlyList<string> statements)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(statements);
        if(accounts.Count is <1 or >MaxAccounts||statements.Count>MaxAccounts)
            throw new ArgumentException("Snapshot account or statement limit exceeded.");
        var declared=accounts.ToArray();
        var fixtures=statements.ToArray();
        if(declared.Length is <1 or >MaxAccounts||fixtures.Length>MaxAccounts||
            declared.Any(x=>x is null)||fixtures.Any(x=>x is null)||
            fixtures.Sum(x=>(long)x.Length)>MaxFixtureChars)
            throw new ArgumentException("Invalid or oversized fictional snapshot.");
        // Copy history first; the review is bound to that copy, not to later registry changes.
        using var registryStream=new MemoryStream();
        registry.Save(registryStream);
        var history=registryStream.ToArray();
        registryStream.Position=0;
        var restored=RacSyntheticPortfolioRegistry.Load(registryStream);
        var ordered=declared.OrderBy(x=>x.PortfolioId,StringComparer.Ordinal).ThenBy(x=>x.Currency,StringComparer.Ordinal)
            .ThenBy(x=>x.InstitutionId,StringComparer.Ordinal).ThenBy(x=>x.AccountId,StringComparer.Ordinal).ToArray();
        var sorted=fixtures.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        var report=Review.Build(restored,start,end,ordered,sorted);
        var payload=new Payload(Schema,start,end,history,ordered,sorted,report.EvidenceSha256);
        var sha=Digest(payload);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new Envelope(payload,sha));
        if(bytes.Length>MaxBytes)throw new ArgumentException("Snapshot exceeds byte limit.");
        return new(bytes,sha,report);
    }

    public void Save(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new empty seekable stream.",nameof(destination));
        destination.Write(_bytes);
    }

    /// <summary>Exports the reconciled view bound to this immutable fictional snapshot.</summary>
    public void ExportReviewJson(Stream destination)=>Review.WriteReportJson(destination,Report);
    // The private canonical bytes have already passed creation or Load replay.
    internal RacSyntheticPortfolioRegistry RestoreRegistryForReview()
    {
        var envelope=JsonSerializer.Deserialize<Envelope>(_bytes)
            ?? throw new InvalidDataException("Missing fictional snapshot envelope.");
        using var history=new MemoryStream(envelope.Content.RegistryHistory,writable:false);
        return RacSyntheticPortfolioRegistry.Load(history);
    }
    // Reparse only the immutable, bounded fixtures already validated by snapshot creation/replay.
    // No raw fixture text is returned to consumers.
    internal IReadOnlyList<RacSyntheticStatementImport.ParsedFixture> RestoreStatementsForReview()
    {
        var envelope = JsonSerializer.Deserialize<Envelope>(_bytes)
            ?? throw new InvalidDataException("Missing fictional snapshot envelope.");
        return Array.AsReadOnly(envelope.Content.Statements.Select(RacSyntheticStatementImport.Parse).ToArray());
    }

    public static RacSyntheticPortfolioCashSnapshot Load(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(!source.CanRead||!source.CanSeek||source.Position!=0||source.Length is <1 or >MaxBytes)
            throw new InvalidDataException("Invalid or oversized snapshot stream.");
        try
        {
            var bytes=new byte[(int)source.Length];
            source.ReadExactly(bytes);
            if(source.ReadByte()!=-1)throw new InvalidDataException("Snapshot length changed.");
            var envelope=JsonSerializer.Deserialize<Envelope>(bytes);
            if(envelope?.Content is not {} payload||payload.Schema!=Schema||payload.RegistryHistory is null||
               payload.Accounts is null||payload.Statements is null||
               envelope.SnapshotSha256!=Digest(payload))
                throw new InvalidDataException("Snapshot schema or digest mismatch.");
            using var history=new MemoryStream(payload.RegistryHistory,writable:false);
            var registry=RacSyntheticPortfolioRegistry.Load(history);
            var restored=Create(registry,payload.Start,payload.End,payload.Accounts,payload.Statements);
            // Exact canonical bytes reject ambiguous/unknown fields, altered report digests,
            // duplicate keys and noncanonical registry histories even with a recomputed hash.
            if(!bytes.AsSpan().SequenceEqual(restored._bytes))
                throw new InvalidDataException("Snapshot replay or canonical format mismatch.");
            return restored;
        }
        catch(Exception ex) when(ex is JsonException or ArgumentException or InvalidOperationException or OverflowException or EndOfStreamException)
        {
            throw new InvalidDataException("Invalid fictional cash snapshot.",ex);
        }
    }

    private static string Digest(Payload payload)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)));
}
