using System.Data;
using Microsoft.Data.SqlClient;
using RAC.Application;
using Archive=RAC.Application.RacSyntheticDocumentRevisionArchive;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Infrastructure;

/// <summary>Unregistered, disposable LocalDB adapter only. No production SQL connection or migration.
/// The test schema is explicit and separate from operational memory tables.</summary>
internal sealed class RacSyntheticDocumentArchiveSqlStore(Func<SqlConnection> connectionFactory)
{
    private const string Prefix="RAC_DOCUMENT_ARCHIVE_TEST_";

    public async Task<string> SaveAsync(Archive.Snapshot snapshot,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var identity=snapshot.Review.EvidenceSha256;
        ValidateIdentity(identity);
        using var buffer=new MemoryStream();
        Archive.Write(buffer,snapshot);
        var bytes=buffer.ToArray();
        await using var connection=await OpenFixtureAsync(ct);
        await using var transaction=(SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var prior=await FindAsync(connection,transaction,identity,ct);
        if(prior is not null)
        {
            _=Decode(prior,identity);
            if(!prior.AsSpan().SequenceEqual(bytes))throw new InvalidDataException("Fictional snapshot identity differs from saved bytes.");
        }
        else
        {
            await using var command=connection.CreateCommand();command.Transaction=transaction;
            command.CommandText="INSERT INTO dbo.SyntheticDocumentArchive(SnapshotSha256,Payload) VALUES(@digest,@payload)";
            command.Parameters.Add("@digest",SqlDbType.Char,64).Value=identity;
            command.Parameters.Add("@payload",SqlDbType.VarBinary,-1).Value=bytes;
            if(await command.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Fictional snapshot was not inserted.");
        }
        await transaction.CommitAsync(ct);
        return identity;
    }

    public async Task<Archive.Snapshot> LoadAsync(string identity,CancellationToken ct)
    {
        ValidateIdentity(identity);
        await using var connection=await OpenFixtureAsync(ct);
        var bytes=await FindAsync(connection,null,identity,ct)??throw new FileNotFoundException("Fictional snapshot unavailable.");
        return Decode(bytes,identity);
    }

    public async Task<string> AppendAsync(string priorIdentity,IReadOnlyList<Entry> incoming,CancellationToken ct)=>
        await SaveAsync(Archive.Append(await LoadAsync(priorIdentity,ct),incoming),ct);

    public async Task<RacSyntheticDocumentArchiveQuery.Result> QueryAsync(string identity,RacSyntheticDocumentArchiveQuery.Filter filter,CancellationToken ct)=>
        RacSyntheticDocumentArchiveQuery.Search(await LoadAsync(identity,ct),filter);

    public async Task<RacSyntheticDocumentArchiveQuery.Difference> CompareAsync(string priorIdentity,string candidateIdentity,CancellationToken ct)=>
        RacSyntheticDocumentArchiveQuery.Compare(await LoadAsync(priorIdentity,ct),await LoadAsync(candidateIdentity,ct));

    /// <summary>Exports two explicit immutable fictional snapshots through the existing comparison renderer.</summary>
    public async Task ExportComparisonJsonAsync(string priorIdentity,string candidateIdentity,Stream destination,CancellationToken ct)
    {
        ValidateIdentity(priorIdentity);
        ValidateIdentity(candidateIdentity);
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new empty seekable fictional comparison destination.",nameof(destination));
        ct.ThrowIfCancellationRequested();
        var prior=await LoadAsync(priorIdentity,ct);
        ct.ThrowIfCancellationRequested();
        var candidate=await LoadAsync(candidateIdentity,ct);
        ct.ThrowIfCancellationRequested();
        RacSyntheticDocumentArchiveQuery.ExportComparisonJson(destination,prior,candidate);
    }

    /// <summary>Projects a selected immutable fictional snapshot using the existing consultive Brain graph.</summary>
    public async Task<RacSyntheticArchiveBrainProjection.Report> ProjectBrainAsync(string identity,
        RacSyntheticDocumentArchiveQuery.Filter filter,DateTimeOffset observedUtc,
        DateTimeOffset expiresUtc,DateTimeOffset asOf,CancellationToken ct)
    {
        var snapshot=await LoadAsync(identity,ct);
        ct.ThrowIfCancellationRequested();
        return RacSyntheticArchiveBrainProjection.Project(snapshot,filter,observedUtc,expiresUtc,asOf);
    }

    /// <summary>Exports the existing hypothetical projection from a restored
    /// fictional archive. No operational memory persistence or proof of authority.</summary>
    public async Task ExportMemoryJsonAsync(string identity,Stream destination,
        RacSyntheticDocumentArchiveQuery.Filter filter,DateTimeOffset observedUtc,
        DateTimeOffset expiresUtc,DateTimeOffset asOf,CancellationToken ct)
    {
        ValidateIdentity(identity);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(filter);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new empty seekable stream.",nameof(destination));
        ct.ThrowIfCancellationRequested();
        var snapshot=await LoadAsync(identity,ct);
        ct.ThrowIfCancellationRequested();
        // Reuse the bounded exporter and check cancellation before disclosing bytes.
        using var buffer=new MemoryStream();
        RacSyntheticArchiveMemoryConsolidation.ExportJson(buffer,snapshot,filter,observedUtc,expiresUtc,asOf);
        ct.ThrowIfCancellationRequested();
        buffer.WriteTo(destination);
    }

    /// <summary>Restore a caller-selected canonical fictional snapshot into the disposable store.</summary>
    public async Task<string> ImportAsync(string expectedIdentity,Stream source,CancellationToken ct)
    {
        ValidateIdentity(expectedIdentity);
        ArgumentNullException.ThrowIfNull(source);
        if(!source.CanRead||(source.CanSeek&&source.Position!=0))
            throw new ArgumentException("Use an unread fictional snapshot stream.",nameof(source));
        ct.ThrowIfCancellationRequested();
        var snapshot=Archive.Read(source);
        if(snapshot.Review.EvidenceSha256!=expectedIdentity)
            throw new InvalidDataException("Imported fictional snapshot does not match the declared identity.");
        ct.ThrowIfCancellationRequested();
        return await SaveAsync(snapshot,ct);
    }

    /// <summary>Export to a caller-owned new empty stream without replacing existing bytes.</summary>
    public async Task ExportAsync(string identity,Stream destination,CancellationToken ct)
    {
        ValidateIdentity(identity);
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new empty seekable stream.",nameof(destination));
        var snapshot=await LoadAsync(identity,ct);
        ct.ThrowIfCancellationRequested();
        Archive.Write(destination,snapshot);
    }

    /// <summary>Exports the selected immutable fictional graph, without writing to SQL.</summary>
    public async Task ExportBrainJsonAsync(string identity,Stream destination,
        RacSyntheticDocumentArchiveQuery.Filter filter,DateTimeOffset observedUtc,
        DateTimeOffset expiresUtc,DateTimeOffset asOf,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new empty seekable stream.",nameof(destination));
        ct.ThrowIfCancellationRequested();
        var snapshot=await LoadAsync(identity,ct);
        ct.ThrowIfCancellationRequested();
        RacSyntheticArchiveBrainProjection.ExportJson(destination,snapshot,filter,observedUtc,expiresUtc,asOf);
    }
    private async Task<SqlConnection> OpenFixtureAsync(CancellationToken ct)
    {
        var connection=connectionFactory();
        try
        {
            var builder=new SqlConnectionStringBuilder(connection.ConnectionString);
            if(!string.Equals(builder.DataSource,@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)||
                !builder.IntegratedSecurity||!ValidDatabase(builder.InitialCatalog))
                throw new ArgumentException("Use a disposable fictional LocalDB database only.");
            await connection.OpenAsync(ct);
            if(connection.Database!=builder.InitialCatalog)throw new InvalidOperationException("Unexpected fixture database.");
            return connection;
        }
        catch{await connection.DisposeAsync();throw;}
    }

    private static bool ValidDatabase(string name)=>name.StartsWith(Prefix,StringComparison.Ordinal)&&
        Guid.TryParseExact(name[Prefix.Length..],"N",out _);

    private static async Task<byte[]?> FindAsync(SqlConnection connection,SqlTransaction? transaction,string identity,CancellationToken ct)
    {
        await using var command=connection.CreateCommand();command.Transaction=transaction;
        command.CommandText=transaction is null
            ?"SELECT Payload FROM dbo.SyntheticDocumentArchive WHERE SnapshotSha256=@digest"
            :"SELECT Payload FROM dbo.SyntheticDocumentArchive WITH (UPDLOCK,HOLDLOCK) WHERE SnapshotSha256=@digest";
        command.Parameters.Add("@digest",SqlDbType.Char,64).Value=identity;
        return (byte[]?)await command.ExecuteScalarAsync(ct);
    }

    private static Archive.Snapshot Decode(byte[] bytes,string identity)
    {
        using var stream=new MemoryStream(bytes,writable:false);
        var snapshot=Archive.Read(stream);
        if(snapshot.Review.EvidenceSha256!=identity)throw new InvalidDataException("Fictional snapshot differs from requested identity.");
        return snapshot;
    }

    private static void ValidateIdentity(string identity)
    {
        if(identity is not {Length:64}||!identity.All(c=>c is >='A' and <='F' or >='0' and <='9'))
            throw new ArgumentException("Invalid fictional snapshot identity.",nameof(identity));
    }
}
