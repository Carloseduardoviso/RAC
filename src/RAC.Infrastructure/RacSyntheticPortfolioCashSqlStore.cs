using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using RAC.Application;
using Snapshot=RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Continuity=RAC.Application.RacPatrimonialPeriodContinuity;
using Bridge=RAC.Application.RacSyntheticCashSnapshotPeriodContinuity;

namespace RAC.Infrastructure;

/// <summary>Unregistered disposable LocalDB adapter for canonical fictional snapshots only.
/// No operational database, real account, custody or transaction authority.</summary>
internal sealed class RacSyntheticPortfolioCashSqlStore(Func<SqlConnection> connectionFactory)
{
    private const string Prefix="RAC_PORTFOLIO_CASH_TEST_";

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
            command.CommandText="INSERT INTO dbo.SyntheticPortfolioCash(SnapshotSha256,Payload) VALUES(@digest,@payload)";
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

    public sealed record MonthReference(string SnapshotSha256,Continuity.MonthInput DeclaredMonth);

    /// <summary>Read-only review of exact caller-selected fictional monthly snapshots.</summary>
    public async Task<Bridge.BoundReport> ReviewContinuityAsync(Continuity.Request request,
        IReadOnlyList<MonthReference> references,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(references);
        ct.ThrowIfCancellationRequested();
        var start=request.StartUtc.ToUniversalTime();
        if(request.Mode!=RacPatrimonialSimulation.SyntheticMode||request.OwnerId!="synth_owner"||
            request.Months is <2 or >12||references.Count!=request.Months||
            request.ExpectedAccounts is null||request.ExpectedAccounts.Count is <1 or >64||
            start==default||start.Day!=1||start.TimeOfDay!=TimeSpan.Zero||start.Year>=9999||
            request.EvaluatedUtc<start.AddMonths(request.Months))
            throw new ArgumentException("Invalid fictional continuity selection.");

        var accounts=request.ExpectedAccounts.Take(65).ToArray();
        var selected=references.Take(13).ToArray();
        if(accounts.Length!=request.ExpectedAccounts.Count||accounts.Any(a=>a is null)||
            accounts.Distinct().Count()!=accounts.Length||selected.Length!=request.Months||
            selected.Any(x=>x is null||x.DeclaredMonth is null)||
            selected.Select(x=>x.SnapshotSha256).Distinct(StringComparer.Ordinal).Count()!=selected.Length)
            throw new ArgumentException("Invalid or duplicate fictional continuity selection.");

        // Freeze and bound supplied declarations before any SQL connection.
        var ordered=selected.OrderBy(x=>x.DeclaredMonth.StartUtc).ToArray();
        var frozen=new List<MonthReference>();
        int movements=0;
        for(int i=0;i<ordered.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var reference=ordered[i];var month=reference.DeclaredMonth;
            ValidateIdentity(reference.SnapshotSha256);
            if(month.StartUtc!=start.AddMonths(i)||month.Statements is null||
                month.Statements.Count!=accounts.Length||month.Movements is null||
                month.Movements.Count>10000-movements)
                throw new ArgumentException("Invalid fictional monthly declarations.");
            var statements=month.Statements.Take(accounts.Length+1).ToArray();
            var rows=month.Movements.Take(10001-movements).ToArray();
            if(statements.Length!=accounts.Length||rows.Length!=month.Movements.Count||
                rows.Length>10000-movements||statements.Any(x=>x is null)||rows.Any(x=>x is null))
                throw new ArgumentException("Invalid fictional receipt capacity.");
            movements+=rows.Length;
            frozen.Add(reference with{DeclaredMonth=month with{Statements=statements,Movements=rows}});
        }
        var inputs=new List<Bridge.Input>();
        foreach(var reference in frozen)
        {
            ct.ThrowIfCancellationRequested();
            inputs.Add(new(await LoadAsync(reference.SnapshotSha256,ct),reference.DeclaredMonth));
        }
        ct.ThrowIfCancellationRequested();
        var report=Bridge.Evaluate(request with{ExpectedAccounts=accounts},inputs.AsReadOnly());
        ct.ThrowIfCancellationRequested();
        return report;
    }

    /// <summary>Exports the exact passive review recovered from fictional LocalDB snapshots.</summary>
    public async Task ExportContinuityJsonAsync(Continuity.Request request,IReadOnlyList<MonthReference> references,
        Stream destination,CancellationToken ct)
    {
        ValidateDestination(destination);
        ct.ThrowIfCancellationRequested();
        var report=await ReviewContinuityAsync(request,references,ct);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_CASH_CONTINUITY_EXPORT_V1",Scope="SYNTHETIC_ONLY",Report=report
        });
        if(bytes.Length>4*1024*1024)throw new InvalidDataException("Fictional continuity export exceeds limit.");
        ct.ThrowIfCancellationRequested();
        destination.Write(bytes);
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
            ?"SELECT Payload FROM dbo.SyntheticPortfolioCash WHERE SnapshotSha256=@digest"
            :"SELECT Payload FROM dbo.SyntheticPortfolioCash WITH (UPDLOCK,HOLDLOCK) WHERE SnapshotSha256=@digest";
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