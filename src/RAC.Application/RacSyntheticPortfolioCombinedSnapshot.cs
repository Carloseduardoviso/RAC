using System.Security.Cryptography;
using System.Text.Json;
using Cash = RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Combined = RAC.Application.RacSyntheticPortfolioCombinedReview;
using Positions = RAC.Application.RacSyntheticPortfolioPositionReview;

namespace RAC.Application;

/// <summary>
/// Portable snapshot of the exact cash fixture and its declared fictional positions.
/// Restores the consultative review without caller-supplied external position fixtures.
/// Digest and replay establish consistency only, not authenticity or financial authority.
/// </summary>
public sealed class RacSyntheticPortfolioCombinedSnapshot
{
    private const string Schema = "RAC_SYNTHETIC_PORTFOLIO_COMBINED_SNAPSHOT_V1";
    private const int MaxBytes = 16 * 1024 * 1024;
    private const int MaxAccounts = 100, MaxPositions = 1000;
    private sealed record Payload(string Schema, DateOnly AsOf, string CashSnapshotSha256,
        byte[] CashSnapshot, Positions.Declaration[] Declarations,
        Positions.Statement[] Statements, string ReviewSha256);
    private sealed record Envelope(Payload Content, string SnapshotSha256);

    private readonly byte[] _bytes;
    private readonly Cash _cash;
    private readonly Positions.Declaration[] _declarations;
    private readonly Positions.Statement[] _statements;
    public string SnapshotSha256 { get; }
    public Combined.Report Report { get; }

    private RacSyntheticPortfolioCombinedSnapshot(byte[] bytes, string identity, Combined.Report report,
        Cash cash, Positions.Declaration[] declarations, Positions.Statement[] statements)
    {
        (_bytes, SnapshotSha256, Report) = (bytes, identity, report);
        (_cash, _declarations, _statements) = (cash, declarations, statements);
    }

    public static RacSyntheticPortfolioCombinedSnapshot Create(Cash cash,
        IReadOnlyList<Positions.Declaration> declarations, IReadOnlyList<Positions.Statement> statements)
    {
        ArgumentNullException.ThrowIfNull(cash);
        ArgumentNullException.ThrowIfNull(declarations);
        ArgumentNullException.ThrowIfNull(statements);
        if (declarations.Count is < 1 or > MaxAccounts || statements.Count > MaxAccounts)
            throw new ArgumentException("Invalid fictional position fixture count.");

        // Copy the caller's bounded collections before evaluation.
        var declared = declarations.Take(MaxAccounts + 1).ToArray();
        var observed = statements.Take(MaxAccounts + 1).ToArray();
        if (declared.Length is < 1 or > MaxAccounts || observed.Length > MaxAccounts ||
            declared.Any(x => x is null) || observed.Any(x => x is null))
            throw new ArgumentException("Invalid fictional position fixture count.");
        var expectedCount = 0;
        var observedCount = 0;
        for (var i = 0; i < declared.Length; i++)
            declared[i] = declared[i] with { Positions = CopyPositions(declared[i].Positions, ref expectedCount) };
        for (var i = 0; i < observed.Length; i++)
            observed[i] = observed[i] with { Positions = CopyPositions(observed[i].Positions, ref observedCount) };

        var report = Combined.Build(cash, declared, observed);
        // Reuse the validated, canonically ordered and normalized review declarations.
        // A present empty statement is retained; a missing statement stays absent.
        var accounts = report.PositionReview.Accounts;
        var canonicalDeclarations = accounts.Select(a => new Positions.Declaration(a.Scope,
            a.Positions.Where(p => p.Expected is not null).Select(p => p.Expected!).ToArray())).ToArray();
        var canonicalStatements = accounts.Where(a => a.Status != "STATEMENT_MISSING")
            .Select(a => new Positions.Statement(a.Scope, report.AsOf,
                a.Positions.Where(p => p.Observed is not null).Select(p => p.Observed!).ToArray())).ToArray();

        using var cashBytes = new MemoryStream();
        cash.Save(cashBytes);
        var payload = new Payload(Schema, report.AsOf, cash.SnapshotSha256, cashBytes.ToArray(),
            canonicalDeclarations, canonicalStatements, report.EvidenceSha256);
        var identity = Digest(payload);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(payload, identity));
        if (bytes.Length > MaxBytes) throw new ArgumentException("Fictional combined snapshot exceeds byte limit.");
        return new(bytes, identity, report, cash, canonicalDeclarations, canonicalStatements);
    }

    public void Save(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite || !destination.CanSeek || destination.Position != 0 || destination.Length != 0)
            throw new ArgumentException("Use a new empty seekable stream.", nameof(destination));
        destination.Write(_bytes);
    }

    public void ExportReviewJson(Stream destination) =>
        Combined.ExportJson(destination, _cash, _declarations, _statements);

    public static RacSyntheticPortfolioCombinedSnapshot Load(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek || source.Position != 0 || source.Length is < 1 or > MaxBytes)
            throw new InvalidDataException("Invalid or oversized fictional combined snapshot stream.");
        try
        {
            var bytes = new byte[(int)source.Length];
            source.ReadExactly(bytes);
            if (source.ReadByte() != -1) throw new InvalidDataException("Snapshot length changed.");
            var envelope = JsonSerializer.Deserialize<Envelope>(bytes);
            if (envelope?.Content is not {} payload || payload.Schema != Schema ||
                payload.CashSnapshot is null || payload.Declarations is null || payload.Statements is null ||
                envelope.SnapshotSha256 != Digest(payload))
                throw new InvalidDataException("Fictional combined snapshot schema or digest mismatch.");

            using var cashBytes = new MemoryStream(payload.CashSnapshot, writable:false);
            var cash = Cash.Load(cashBytes);
            if (payload.CashSnapshotSha256 != cash.SnapshotSha256 || payload.AsOf != cash.Report.End)
                throw new InvalidDataException("Fictional cash identity or closing boundary differs.");
            var restored = Create(cash, payload.Declarations, payload.Statements);
            if (!bytes.AsSpan().SequenceEqual(restored._bytes))
                throw new InvalidDataException("Fictional combined snapshot replay or canonical format mismatch.");
            return restored;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or
            OverflowException or EndOfStreamException)
        {
            throw new InvalidDataException("Invalid fictional combined snapshot.", ex);
        }
    }

    private static Positions.Position[] CopyPositions(IReadOnlyList<Positions.Position> positions, ref int count)
    {
        ArgumentNullException.ThrowIfNull(positions);
        var remaining = MaxPositions - count;
        if (positions.Count > remaining) throw new ArgumentException("Fictional position limit exceeded.");
        var rows = positions.Take(remaining + 1).ToArray();
        if (rows.Length > remaining || rows.Any(x => x is null))
            throw new ArgumentException("Invalid or oversized fictional positions.");
        count += rows.Length;
        return rows;
    }

    private static string Digest(Payload payload) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)));
}
