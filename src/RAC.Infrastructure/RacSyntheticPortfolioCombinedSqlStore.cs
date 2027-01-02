using System.Data;
using Microsoft.Data.SqlClient;
using RAC.Application;
using Snapshot=RAC.Application.RacSyntheticPortfolioCombinedSnapshot;
using BalanceReview=RAC.Application.RacSyntheticPortfolioBalanceReconciliation;

namespace RAC.Infrastructure;

/// <summary>Unregistered disposable LocalDB adapter for canonical self-contained fictional cash and position snapshots only.
/// No operational database, real account, custody or transaction authority.</summary>
internal sealed class RacSyntheticPortfolioCombinedSqlStore(Func<SqlConnection> connectionFactory)
{
    private const string Prefix="RAC_PORTFOLIO_COMBINED_TEST_";

    public async Task<string> SaveAsync(Snapshot snapshot,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var identity=snapshot.SnapshotSha256;
        ValidateIdentity(identity);
        using var buffer=new MemoryStream();snapshot.Save(buffer);
        var bytes=buffer.ToArray();
        await using var connection=await OpenFixtureAsync(ct);
        await using var transaction=(SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var prior=await FindAsync(connection,transaction,identity,ct);
        if(prior is not null)
        {
            _=Decode(prior,identity);
            if(!prior.AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("Fictional snapshot identity differs from saved bytes.");
        }
        else
        {
            await using var command=connection.CreateCommand();command.Transaction=transaction;
            command.CommandText="INSERT INTO dbo.SyntheticPortfolioCombined(SnapshotSha256,Payload) VALUES(@digest,@payload)";
            command.Parameters.Add("@digest",SqlDbType.Char,64).Value=identity;
            command.Parameters.Add("@payload",SqlDbType.VarBinary,-1).Value=bytes;
            if(await command.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Fictional snapshot was not inserted.");
        }
        await transaction.CommitAsync(ct);
        return identity;
    }

    public async Task<Snapshot> LoadAsync(string identity,CancellationToken ct)
    {
        ValidateIdentity(identity);
        await using var connection=await OpenFixtureAsync(ct);
        var bytes=await FindAsync(connection,null,identity,ct)??throw new FileNotFoundException("Fictional snapshot unavailable.");
        ct.ThrowIfCancellationRequested();
        return Decode(bytes,identity);
    }

    /// <summary>Reuses the passive comparison of explicitly declared observations
    /// on an exact restored fictional snapshot. Never queries a router or changes balances.</summary>
    public async Task<BalanceReview.Report> ReviewDeclaredBalancesAsync(string identity,
        IReadOnlyList<BalanceReview.Mapping> mappings,IReadOnlyList<BalanceReview.Observation> observations,
        CancellationToken ct)
    {
        ValidateIdentity(identity);
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(observations);
        ct.ThrowIfCancellationRequested();
        if(mappings.Count is <1 or >26||observations.Count>26)
            throw new ArgumentException("Invalid fictional balance selection.");

        // Preserve bounded caller declarations across the asynchronous restore.
        var declared=mappings.Take(27).ToArray();
        var supplied=observations.Take(27).ToArray();
        if(declared.Length!=mappings.Count||declared.Length is <1 or >26||
            supplied.Length!=observations.Count||supplied.Length>26||
            declared.Any(x=>x is null||x.Scope is null)||supplied.Any(x=>x is null||x.Balance is null)||
            declared.Select(x=>x.Source).Distinct(StringComparer.Ordinal).Count()!=declared.Length||
            declared.Select(x=>x.Scope).Distinct().Count()!=declared.Length||
            supplied.Select(x=>x.Source).Distinct(StringComparer.Ordinal).Count()!=supplied.Length)
            throw new ArgumentException("Invalid or duplicate fictional balance declaration.");
        ct.ThrowIfCancellationRequested();
        var snapshot=await LoadAsync(identity,ct);
        ct.ThrowIfCancellationRequested();
        var report=BalanceReview.Compare(snapshot,declared,supplied);
        ct.ThrowIfCancellationRequested();
        return report;
    }

    public async Task<string> ImportAsync(string expectedIdentity,Stream source,CancellationToken ct)
    {
        ValidateIdentity(expectedIdentity);
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();
        var snapshot=Snapshot.Load(source);
        if(snapshot.SnapshotSha256!=expectedIdentity)
            throw new InvalidDataException("Imported fictional snapshot does not match its declared identity.");
        ct.ThrowIfCancellationRequested();
        return await SaveAsync(snapshot,ct);
    }

    public async Task ExportAsync(string identity,Stream destination,CancellationToken ct)
    {
        ValidateDestination(destination);
        var snapshot=await LoadAsync(identity,ct);
        ct.ThrowIfCancellationRequested();
        snapshot.Save(destination);
    }

    public async Task ExportReviewJsonAsync(string identity,Stream destination,CancellationToken ct)
    {
        ValidateDestination(destination);
        var snapshot=await LoadAsync(identity,ct);
        ct.ThrowIfCancellationRequested();
        snapshot.ExportReviewJson(destination);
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
            if(connection.Database!=builder.InitialCatalog)
                throw new InvalidOperationException("Unexpected fixture database.");
            return connection;
        }
        catch{await connection.DisposeAsync();throw;}
    }

    private static async Task<byte[]?> FindAsync(SqlConnection connection,SqlTransaction? transaction,string identity,CancellationToken ct)
    {
        await using var command=connection.CreateCommand();command.Transaction=transaction;
        command.CommandText=transaction is null
            ?"SELECT Payload FROM dbo.SyntheticPortfolioCombined WHERE SnapshotSha256=@digest"
            :"SELECT Payload FROM dbo.SyntheticPortfolioCombined WITH (UPDLOCK,HOLDLOCK) WHERE SnapshotSha256=@digest";
        command.Parameters.Add("@digest",SqlDbType.Char,64).Value=identity;
        return (byte[]?)await command.ExecuteScalarAsync(ct);
    }

    private static Snapshot Decode(byte[] bytes,string identity)
    {
        using var stream=new MemoryStream(bytes,writable:false);
        var snapshot=Snapshot.Load(stream);
        if(snapshot.SnapshotSha256!=identity)throw new InvalidDataException("Fictional snapshot differs from requested identity.");
        return snapshot;
    }

    private static bool ValidDatabase(string name)=>name.StartsWith(Prefix,StringComparison.Ordinal)&&
        Guid.TryParseExact(name[Prefix.Length..],"N",out _);
    private static void ValidateIdentity(string identity)
    {
        if(identity is not {Length:64}||!identity.All(c=>c is >='A' and <='F' or >='0' and <='9'))
            throw new ArgumentException("Invalid fictional snapshot identity.",nameof(identity));
    }
    private static void ValidateDestination(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new empty seekable stream.",nameof(destination));
    }
}