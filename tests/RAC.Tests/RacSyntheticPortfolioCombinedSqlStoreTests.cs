using Microsoft.Data.SqlClient;
using RAC.Application;
using RAC.Infrastructure;
using Snapshot=RAC.Application.RacSyntheticPortfolioCombinedSnapshot;
using Cash=RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Positions=RAC.Application.RacSyntheticPortfolioPositionReview;
using Review=RAC.Application.RacSyntheticPortfolioCashReview;
using BalanceReview=RAC.Application.RacSyntheticPortfolioBalanceReconciliation;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioCombinedSqlStoreTests
{
    private static readonly DateOnly Start=new(2026,1,1),End=new(2026,2,1);
    private static readonly DateTimeOffset At=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Review.ExpectedAccount A=new("SYNTH_A","SYNTH_BROKER1","SYNTH_ACCOUNT1","BRL");
    private static readonly Review.ExpectedAccount B=new("SYNTH_A","SYNTH_BROKER2","SYNTH_ACCOUNT2","BRL");
    private static readonly Review.ExpectedAccount C=new("SYNTH_B","SYNTH_BROKER1","SYNTH_ACCOUNT3","USD");
    private static RacSyntheticPortfolioRegistry Registry()
    {
        var r=new RacSyntheticPortfolioRegistry();
        r.Create("SYNTH_A","A",At);r.Create("SYNTH_B","B",At);return r;
    }
    private static string FixtureText(Review.ExpectedAccount a,int closing=1300)=>
        $"source,account,currency,start,end,opening,closing,count\n{a.InstitutionId},{a.AccountId},{a.Currency},2026-01-01,2026-02-01,1000,{closing},2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";
    private static Snapshot Sample(bool missing=false)
    {
        var cash=Cash.Create(Registry(),Start,End,[A,B,C],[FixtureText(A),FixtureText(B),FixtureText(C)]);
        var position=new Positions.Position("SYNTH_ASSET","EQUITY",1,700,800);
        Positions.Declaration[] declarations=[new(A,[position]),new(B,[]),new(C,[position])];
        Positions.Statement[] statements=declarations.Where(d=>!missing||d.Scope!=B).Select(d=>new Positions.Statement(d.Scope,End,d.Positions)).ToArray();
        return Snapshot.Create(cash,declarations,statements);
    }
    private static byte[] Bytes(Snapshot snapshot){using var s=new MemoryStream();snapshot.Save(s);return s.ToArray();}
    private static byte[] ReportBytes(Snapshot snapshot){using var s=new MemoryStream();snapshot.ExportReviewJson(s);return s.ToArray();}

    [Fact]
    public async Task Combined_snapshot_roundtrip_and_independent_restore_preserve_exact_report()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var first=await Fixture.CreateAsync();
        await using var second=await Fixture.CreateAsync();
        var snapshot=Sample(true);
        var id=await first.Store().SaveAsync(snapshot,default);
        Assert.Equal(snapshot.SnapshotSha256,id);
        using var archive=new MemoryStream();
        await first.Store().ExportAsync(id,archive,default);
        Assert.Equal(Bytes(snapshot),archive.ToArray());
        archive.Position=0;
        Assert.Equal(id,await second.Store().ImportAsync(id,archive,default));
        var recovered=await second.Store().LoadAsync(id,default);
        Assert.Equal(Bytes(snapshot),Bytes(recovered));
        using var review=new MemoryStream();
        await second.Store().ExportReviewJsonAsync(id,review,default);
        Assert.Equal(ReportBytes(snapshot),review.ToArray());
        Assert.Equal("STATEMENT_MISSING",Assert.Single(recovered.Report.Accounts,x=>x.Scope==B).PositionStatus);
        Assert.Null(Assert.Single(recovered.Report.Portfolios,x=>x.Currency=="BRL").DeclaredCombinedMinorUnits);
        Assert.Equal(2100L,Assert.Single(recovered.Report.Portfolios,x=>x.Currency=="USD").DeclaredCombinedMinorUnits);
        Assert.False(recovered.Report.TradingAuthorized);
        Assert.False(recovered.Report.TransferAuthorized);
        Assert.False(recovered.Report.CustodyVerified);
        Assert.False(recovered.Report.MarketPricesVerified);
        Assert.Equal(1L,await first.CountAsync());
        Assert.Equal(1L,await second.CountAsync());
    }

    [Fact]
    public async Task Idempotent_saves_and_different_statements_preserve_separate_snapshots()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var complete=Sample();
        var ids=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>db.Store().SaveAsync(complete,default)));
        Assert.All(ids,id=>Assert.Equal(complete.SnapshotSha256,id));
        var missing=Sample(true);
        var other=await db.Store().SaveAsync(missing,default);
        Assert.NotEqual(ids[0],other);
        Assert.True((await db.Store().LoadAsync(ids[0],default)).Report.Complete);
        Assert.False((await db.Store().LoadAsync(other,default)).Report.Complete);
        Assert.Equal(2L,await db.CountAsync());
    }

    [Fact]
    public async Task Rejected_import_and_missing_identity_leave_destinations_intact()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var sample=Sample();
        var identity=await db.Store().SaveAsync(sample,default);
        using var bytes=new MemoryStream(Bytes(sample),false);
        await Assert.ThrowsAsync<InvalidDataException>(()=>db.Store().ImportAsync(new string('F',64),bytes,default));
        using var missing=new MemoryStream();
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ExportReviewJsonAsync(new string('F',64),missing,default));
        using var existing=new MemoryStream(new byte[]{42});
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ExportAsync(identity,existing,default));
        Assert.Equal(new byte[]{42},existing.ToArray());
        Assert.Equal(0L,missing.Length);
        Assert.Equal(1L,await db.CountAsync());
    }

    [Fact]
    public async Task Precancelled_operations_leave_existing_snapshot_and_empty_outputs_unchanged()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var original=Sample();
        var candidate=Sample(true);
        var store=db.Store();
        var originalId=await store.SaveAsync(original,default);
        using var ct=new CancellationTokenSource();
        ct.Cancel();
        using var input=new MemoryStream(Bytes(candidate),false);
        using var snapshotOutput=new MemoryStream();
        using var reportOutput=new MemoryStream();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.SaveAsync(candidate,ct.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ImportAsync(candidate.SnapshotSha256,input,ct.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.LoadAsync(originalId,ct.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ExportAsync(originalId,snapshotOutput,ct.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ExportReviewJsonAsync(originalId,reportOutput,ct.Token));

        Assert.Equal(0L,input.Position);
        Assert.Equal(0L,snapshotOutput.Length);
        Assert.Equal(0L,snapshotOutput.Position);
        Assert.Equal(0L,reportOutput.Length);
        Assert.Equal(0L,reportOutput.Position);
        Assert.Equal(1L,await db.CountAsync());
        Assert.Equal(Bytes(original),Bytes(await store.LoadAsync(originalId,default)));
        await Assert.ThrowsAsync<FileNotFoundException>(()=>store.LoadAsync(candidate.SnapshotSha256,default));
    }

    [Fact]
    public async Task Truncated_restore_leaves_independent_destination_snapshot_unchanged()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var source=await Fixture.CreateAsync();
        await using var destination=await Fixture.CreateAsync();
        var preserved=Sample();
        var candidate=Sample(true);
        var preservedId=await destination.Store().SaveAsync(preserved,default);
        var candidateId=await source.Store().SaveAsync(candidate,default);
        using var archive=new MemoryStream();
        await source.Store().ExportAsync(candidateId,archive,default);
        var exported=archive.ToArray();
        using var truncated=new MemoryStream(exported[..^1],false);

        await Assert.ThrowsAsync<InvalidDataException>(()=>destination.Store().ImportAsync(candidateId,truncated,default));

        Assert.Equal(1L,await destination.CountAsync());
        await Assert.ThrowsAsync<FileNotFoundException>(()=>destination.Store().LoadAsync(candidateId,default));
        using var unchanged=new MemoryStream();
        await destination.Store().ExportAsync(preservedId,unchanged,default);
        Assert.Equal(Bytes(preserved),unchanged.ToArray());
        Assert.Equal(exported,Bytes(await source.Store().LoadAsync(candidateId,default)));
    }

    [Fact]
    public async Task Nonfixture_connection_is_rejected_before_open()
    {
        var store=new RacSyntheticPortfolioCombinedSqlStore(()=>new SqlConnection(
            "Server=(localdb)\\MSSQLLocalDB;Database=RAC_NOT_A_FIXTURE;Integrated Security=true;Connect Timeout=1"));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.LoadAsync(new string('A',64),default));
    }
    private static Snapshot BalanceSample(int? cash,bool positionStatement=true,bool emptyPositions=false)
    {
        var text=$"source,account,currency,start,end,opening,closing,count\n{A.InstitutionId},{A.AccountId},{A.Currency},2026-01-01,2026-02-01,{cash},{cash},0\nline,booked,kind,amount";
        var registry=new RacSyntheticPortfolioRegistry();registry.Create(A.PortfolioId,"A",At);
        var snapshot=Cash.Create(registry,Start,End,[A],cash.HasValue?[text]:[]);
        var position=new Positions.Position("SYNTH_ASSET","EQUITY",2,700,800);
        Positions.Declaration[] declared=[new(A,emptyPositions?[]:[position])];
        Positions.Statement[] observed=positionStatement?[new(A,End,declared[0].Positions)]:[];
        return Snapshot.Create(snapshot,declared,observed);
    }
    private static readonly BalanceReview.Mapping Mapping=new("EXEMPLO_A",A,"SYNTH_ASSET");
    private static BalanceReview.Observation Observation(int cash,int quantity)=>
        new("EXEMPLO_A",End,"BRL","SYNTH_ASSET",new RacPaperRoutingSimulation.Balance(cash,quantity,0));

    private static void AssertPassive(BalanceReview.Report report)
    {
        Assert.Equal("DECLARED_BALANCE_COMPARISON_ONLY",report.Scope);
        Assert.False(report.ObservationTimeVerified);
        Assert.False(report.ObservationCurrencyVerified);
        Assert.False(report.ObservationAssetVerified);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.CustodyVerified);
        Assert.False(report.SettlementVerified);
    }

    [Fact]
    public async Task Restored_single_account_snapshot_reuses_exact_declared_balance_comparison()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var source=await Fixture.CreateAsync();
        await using var restored=await Fixture.CreateAsync();
        var snapshot=BalanceSample(1300);
        var identity=await source.Store().SaveAsync(snapshot,default);
        using var archive=new MemoryStream();
        await source.Store().ExportAsync(identity,archive,default);
        archive.Position=0;
        Assert.Equal(identity,await restored.Store().ImportAsync(identity,archive,default));
        var observation=Observation(1300,2);
        var expected=BalanceReview.Compare(snapshot,[Mapping],[observation]);
        var actual=await restored.Store().ReviewDeclaredBalancesAsync(identity,[Mapping],[observation],default);
        Assert.True(actual.DeclaredMatchComplete);
        Assert.Equal(expected.EvidenceSha256,actual.EvidenceSha256);
        Assert.Equal(expected.Rows,actual.Rows);
        Assert.Equal(identity,actual.SnapshotSha256);
        AssertPassive(actual);
        var mismatch=await restored.Store().ReviewDeclaredBalancesAsync(identity,[Mapping],[Observation(1299,2)],default);
        Assert.False(mismatch.DeclaredMatchComplete);
        Assert.Equal("MISMATCH",Assert.Single(mismatch.Rows).CashStatus);
        Assert.Equal("MATCH",Assert.Single(mismatch.Rows).QuantityStatus);
        AssertPassive(mismatch);
        Assert.Equal(Bytes(snapshot),Bytes(await restored.Store().LoadAsync(identity,default)));
        Assert.Equal(1L,await source.CountAsync());
        Assert.Equal(1L,await restored.CountAsync());
    }

    [Fact]
    public async Task Persistence_preserves_known_zero_unknown_and_rejects_ambiguous_mapping()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var zero=BalanceSample(0,emptyPositions:true);
        var missing=BalanceSample(0,positionStatement:false);
        var ambiguous=Sample();
        var zeroId=await db.Store().SaveAsync(zero,default);
        var missingId=await db.Store().SaveAsync(missing,default);
        var ambiguousId=await db.Store().SaveAsync(ambiguous,default);
        var report=await db.Store().ReviewDeclaredBalancesAsync(zeroId,[Mapping],[Observation(0,0)],default);
        var row=Assert.Single(report.Rows);
        Assert.True(report.DeclaredMatchComplete);
        Assert.Equal(0L,row.DeclaredCashMinorUnits);
        Assert.Equal(0m,row.DeclaredQuantity);
        var absent=await db.Store().ReviewDeclaredBalancesAsync(zeroId,[Mapping],[],default);
        Assert.False(absent.DeclaredMatchComplete);
        Assert.Equal("NOT_OBSERVED",Assert.Single(absent.Rows).CashStatus);
        Assert.Null(Assert.Single(absent.Rows).FixtureCashMinorUnits);
        var incomplete=await db.Store().ReviewDeclaredBalancesAsync(missingId,[Mapping],[Observation(0,0)],default);
        Assert.False(incomplete.DeclaredMatchComplete);
        Assert.Equal("NOT_OBSERVED",Assert.Single(incomplete.Rows).QuantityStatus);
        Assert.Null(Assert.Single(incomplete.Rows).DeclaredQuantity);
        AssertPassive(report);AssertPassive(absent);AssertPassive(incomplete);
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ReviewDeclaredBalancesAsync(ambiguousId,[Mapping],[Observation(1300,2)],default));
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ReviewDeclaredBalancesAsync(zeroId,[Mapping],[Observation(0,0) with{DeclaredAsOf=Start}],default));
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ReviewDeclaredBalancesAsync(new string('F',64),[Mapping],[],default));
        Assert.Equal(Bytes(zero),Bytes(await db.Store().LoadAsync(zeroId,default)));
        Assert.Equal(Bytes(missing),Bytes(await db.Store().LoadAsync(missingId,default)));
        Assert.Equal(Bytes(ambiguous),Bytes(await db.Store().LoadAsync(ambiguousId,default)));
        Assert.Equal(3L,await db.CountAsync());
    }

    [Fact]
    public async Task Invalid_or_cancelled_selection_does_not_open_fixture_connection()
    {
        var snapshot=BalanceSample(0,emptyPositions:true);
        var opens=0;
        var store=new RacSyntheticPortfolioCombinedSqlStore(()=>{opens++;throw new InvalidOperationException("Unexpected fixture read");});
        var id=snapshot.SnapshotSha256;
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ReviewDeclaredBalancesAsync("invalid",[Mapping],[],default));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ReviewDeclaredBalancesAsync(id,[],[],default));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ReviewDeclaredBalancesAsync(id,[Mapping,Mapping],[],default));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ReviewDeclaredBalancesAsync(id,[Mapping],[Observation(0,0),Observation(0,0)],default));
        using var ct=new CancellationTokenSource();ct.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ReviewDeclaredBalancesAsync(id,[Mapping],[],ct.Token));
        Assert.Equal(0,opens);
    }

    private static string FixturePath(params string[] parts)
    {
        for(DirectoryInfo? d=new(AppContext.BaseDirectory);d is not null;d=d.Parent)
        {
            var path=Path.Combine(new[]{d.FullName}.Concat(parts).ToArray());
            if(File.Exists(path))return path;
        }
        throw new FileNotFoundException("Fictional fixture file unavailable.");
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string name="RAC_PORTFOLIO_COMBINED_TEST_"+Guid.NewGuid().ToString("N");
        private SqlConnection Connect(string catalog)=>new(new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=catalog,IntegratedSecurity=true,
            TrustServerCertificate=true,Pooling=false,ConnectTimeout=20
        }.ConnectionString);
        public RacSyntheticPortfolioCombinedSqlStore Store()=>new(()=>Connect(name));
        public static async Task<Fixture> CreateAsync()
        {
            var f=new Fixture();
            try
            {
                await using(var master=f.Connect("master"))
                {
                    await master.OpenAsync();
                    await using var command=master.CreateCommand();command.CommandText=$"CREATE DATABASE [{f.name}]";
                    await command.ExecuteNonQueryAsync();
                }
                var ddl=await File.ReadAllTextAsync(FixturePath("docs","sql","stage11-portfolio-combined-fixture-v1.sql"));
                await using var connection=f.Connect(f.name);await connection.OpenAsync();
                await using var cmd=connection.CreateCommand();cmd.CommandText=ddl;await cmd.ExecuteNonQueryAsync();
                return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        public async Task<long> CountAsync()
        {
            await using var connection=Connect(name);await connection.OpenAsync();
            await using var command=connection.CreateCommand();command.CommandText="SELECT COUNT_BIG(*) FROM dbo.SyntheticPortfolioCombined";
            return (long)(await command.ExecuteScalarAsync())!;
        }
        public async ValueTask DisposeAsync()
        {
            await using var connection=Connect("master");await connection.OpenAsync();
            await using var command=connection.CreateCommand();
            command.CommandText=$"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END";
            await command.ExecuteNonQueryAsync();
        }
    }
}