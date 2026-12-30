using Microsoft.Data.SqlClient;
using RAC.Application;
using RAC.Infrastructure;
using Snapshot=RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Review=RAC.Application.RacSyntheticPortfolioCashReview;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioCashSqlStoreTests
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
    private static Snapshot Sample()=>Snapshot.Create(Registry(),Start,End,[A,B,C],[FixtureText(A),FixtureText(B,1400),FixtureText(C)]);
    private static byte[] Bytes(Snapshot snapshot){using var s=new MemoryStream();snapshot.Save(s);return s.ToArray();}
    private static byte[] ReportBytes(Snapshot snapshot){using var s=new MemoryStream();snapshot.ExportReviewJson(s);return s.ToArray();}

    [Fact]
    public async Task Sql_roundtrip_reproduces_snapshot_and_existing_browser_fixture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var sample=Sample();var id=await db.Store().SaveAsync(sample,default);
        Assert.Equal(sample.SnapshotSha256,id);
        var recovered=await db.Store().LoadAsync(id,default);
        Assert.Equal(Bytes(sample),Bytes(recovered));
        using var json=new MemoryStream();await db.Store().ExportReviewJsonAsync(id,json,default);
        Assert.Equal(ReportBytes(sample),json.ToArray());
        Assert.Null(recovered.Report.Portfolios.Single(x=>x.Currency=="BRL").ClosingMinorUnits);
        Assert.Equal(1300L,recovered.Report.Portfolios.Single(x=>x.Currency=="USD").ClosingMinorUnits);
        Assert.False(recovered.Report.TradingAuthorized);
        Assert.Equal(1L,await db.CountAsync());
        Assert.Equal(File.ReadAllBytes(FixturePath("docs","fixtures","portfolio-cash-review-v1.json")),json.ToArray());
    }

    [Fact]
    public async Task Independent_disposable_restore_preserves_exact_snapshot_and_report()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var first=await Fixture.CreateAsync();await using var second=await Fixture.CreateAsync();
        var id=await first.Store().SaveAsync(Sample(),default);
        using var bytes=new MemoryStream();await first.Store().ExportAsync(id,bytes,default);bytes.Position=0;
        Assert.Equal(id,await second.Store().ImportAsync(id,bytes,default));
        using var restored=new MemoryStream();await second.Store().ExportAsync(id,restored,default);
        Assert.Equal(bytes.ToArray(),restored.ToArray());
        Assert.Equal(ReportBytes(await first.Store().LoadAsync(id,default)),ReportBytes(await second.Store().LoadAsync(id,default)));
        Assert.Equal(1L,await first.CountAsync());Assert.Equal(1L,await second.CountAsync());
    }

    [Fact]
    public async Task Repeated_and_concurrent_identical_saves_remain_one_row()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var sample=Sample();
        var ids=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>db.Store().SaveAsync(sample,default)));
        Assert.All(ids,id=>Assert.Equal(sample.SnapshotSha256,id));
        Assert.Equal(1L,await db.CountAsync());
    }

    [Fact]
    public async Task Later_registry_version_does_not_overwrite_earlier_snapshot()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var first=await db.Store().SaveAsync(Sample(),default);
        var registry=Registry();registry.Edit("SYNTH_A",1,"A revised",At.AddDays(1));
        var second=await db.Store().SaveAsync(Snapshot.Create(registry,Start,End,[A,B,C],[FixtureText(A),FixtureText(B,1400),FixtureText(C)]),default);
        Assert.NotEqual(first,second);
        Assert.Equal(1,(await db.Store().LoadAsync(first,default)).Report.Portfolios.Single(x=>x.Currency=="BRL").PortfolioVersion);
        Assert.Equal(2,(await db.Store().LoadAsync(second,default)).Report.Portfolios.Single(x=>x.Currency=="BRL").PortfolioVersion);
        Assert.Equal(2L,await db.CountAsync());
    }

    [Fact]
    public async Task Missing_identity_mismatched_import_and_existing_destination_do_not_write()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var sample=Sample();var id=await db.Store().SaveAsync(sample,default);
        using var input=new MemoryStream(Bytes(sample),false);
        await Assert.ThrowsAsync<InvalidDataException>(()=>db.Store().ImportAsync(new string('F',64),input,default));
        using var missing=new MemoryStream();
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ExportReviewJsonAsync(new string('F',64),missing,default));
        using var existing=new MemoryStream(new byte[]{42});
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ExportAsync(id,existing,default));
        Assert.Equal(new byte[]{42},existing.ToArray());Assert.Equal(0L,missing.Length);
        Assert.Equal(1L,await db.CountAsync());
    }

    [Fact]
    public async Task Nonfixture_connection_is_rejected_before_open()
    {
        var store=new RacSyntheticPortfolioCashSqlStore(()=>new SqlConnection(
            "Server=(localdb)\\MSSQLLocalDB;Database=RAC_NOT_A_FIXTURE;Integrated Security=true;Connect Timeout=1"));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.LoadAsync(new string('A',64),default));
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
    [Fact]
    public async Task Combined_review_replays_from_independent_disposable_sql_restore()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var first=await Fixture.CreateAsync();await using var second=await Fixture.CreateAsync();
        var snapshot=Sample();var id=await first.Store().SaveAsync(snapshot,default);
        using var archive=new MemoryStream();await first.Store().ExportAsync(id,archive,default);archive.Position=0;
        Assert.Equal(id,await second.Store().ImportAsync(id,archive,default));
        var recovered=await second.Store().LoadAsync(id,default);
        var position=new RacSyntheticPortfolioPositionReview.Position("SYNTH_ASSET","EQUITY",1,700,800);
        var declarations=new[]{A,B,C}.Select(a=>new RacSyntheticPortfolioPositionReview.Declaration(a,[position])).ToArray();
        var statements=declarations.Select(d=>new RacSyntheticPortfolioPositionReview.Statement(d.Scope,End,d.Positions)).ToArray();
        using var expected=new MemoryStream();using var actual=new MemoryStream();
        RacSyntheticPortfolioCombinedReview.ExportJson(expected,snapshot,declarations,statements);
        RacSyntheticPortfolioCombinedReview.ExportJson(actual,recovered,declarations,statements);
        Assert.Equal(expected.ToArray(),actual.ToArray());
        var report=RacSyntheticPortfolioCombinedReview.Build(recovered,declarations,statements);
        Assert.Null(Assert.Single(report.Portfolios,p=>p.Currency=="BRL").DeclaredCombinedMinorUnits);
        Assert.Equal(2100L,Assert.Single(report.Portfolios,p=>p.Currency=="USD").DeclaredCombinedMinorUnits);
        Assert.Equal(1L,await first.CountAsync());Assert.Equal(1L,await second.CountAsync());
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string name="RAC_PORTFOLIO_CASH_TEST_"+Guid.NewGuid().ToString("N");
        private SqlConnection Connect(string catalog)=>new(new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=catalog,IntegratedSecurity=true,
            TrustServerCertificate=true,Pooling=false,ConnectTimeout=20
        }.ConnectionString);
        public RacSyntheticPortfolioCashSqlStore Store()=>new(()=>Connect(name));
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
                var ddl=await File.ReadAllTextAsync(FixturePath("docs","sql","stage11-portfolio-cash-fixture-v1.sql"));
                await using var connection=f.Connect(f.name);await connection.OpenAsync();
                await using var cmd=connection.CreateCommand();cmd.CommandText=ddl;await cmd.ExecuteNonQueryAsync();
                return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        public async Task<long> CountAsync()
        {
            await using var connection=Connect(name);await connection.OpenAsync();
            await using var command=connection.CreateCommand();command.CommandText="SELECT COUNT_BIG(*) FROM dbo.SyntheticPortfolioCash";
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