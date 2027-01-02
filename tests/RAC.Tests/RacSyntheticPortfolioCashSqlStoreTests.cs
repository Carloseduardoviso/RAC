using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using RAC.Application;
using RAC.Infrastructure;
using Snapshot=RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Review=RAC.Application.RacSyntheticPortfolioCashReview;
using Continuity=RAC.Application.RacPatrimonialPeriodContinuity;
using Bridge=RAC.Application.RacSyntheticCashSnapshotPeriodContinuity;
using static RAC.Application.RacPatrimonialCashFlowAudit;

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
    private sealed record DeclaredStatement(string Csv,AccountStatement Statement,Movement? Movement);
    private sealed record MonthSample(Snapshot Snapshot,Continuity.MonthInput Declaration);
    private static Account Native(Review.ExpectedAccount scope)=>new("synth_owner",
        scope.InstitutionId.ToLowerInvariant(),scope.AccountId.ToLowerInvariant(),scope.Currency);
    private static DeclaredStatement MonthlyDeclaration(Review.ExpectedAccount scope,DateTimeOffset start,
        string receiptId,long opening,long closing,string? movementId=null,string? lineId=null,
        MovementKind kind=MovementKind.Contribution,long amount=0)
    {
        var end=start.AddMonths(1);
        var csv=$"source,account,currency,start,end,opening,closing,count\n{scope.InstitutionId},{scope.AccountId},{scope.Currency},{start:yyyy-MM-dd},{end:yyyy-MM-dd},{opening},{closing},{(movementId is null?0:1)}\nline,booked,kind,amount";
        var date=start.AddDays(4);
        if(movementId is not null)csv+=$"\n{lineId!.ToUpperInvariant()},{date:yyyy-MM-dd},{kind},{amount}";
        var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv)));
        var account=Native(scope);
        return new(csv,new(account,receiptId,digest,start,end,end,opening,closing,movementId is null?0:1),
            movementId is null?null:new(account,movementId,lineId!,digest,date,end,kind,amount,null));
    }
    private static (MonthSample First,MonthSample Second,Continuity.Request Request) Months(bool compensated=false)
    {
        var feb=At.AddMonths(1);var mar=At.AddMonths(2);
        var january=new[]
        {
            MonthlyDeclaration(A,At,"statement-jan-a",100,150,"movement-jan-a","synth_jan_a",amount:50),
            MonthlyDeclaration(B,At,"statement-jan-b",200,200),
            MonthlyDeclaration(C,At,"statement-jan-c",0,0)
        };
        var february=new[]
        {
            MonthlyDeclaration(A,feb,"statement-feb-a",compensated?160:150,compensated?130:120,
                "movement-feb-a","synth_feb_a",MovementKind.Expense,30),
            MonthlyDeclaration(B,feb,"statement-feb-b",compensated?190:200,compensated?190:200),
            MonthlyDeclaration(C,feb,"statement-feb-c",0,0)
        };
        MonthSample Create(DateTimeOffset start,DeclaredStatement[] entries)=>new(
            Snapshot.Create(Registry(),DateOnly.FromDateTime(start.UtcDateTime),DateOnly.FromDateTime(start.AddMonths(1).UtcDateTime),
                [A,B,C],entries.Select(x=>x.Csv).ToArray()),
            new(start,entries.Select(x=>x.Statement).ToArray(),entries.Where(x=>x.Movement is not null).Select(x=>x.Movement!).ToArray()));
        return (Create(At,january),Create(feb,february),new("SYNTHETIC_PAPER","synth_owner",At,2,mar,[Native(A),Native(B),Native(C)]));
    }

    private static async Task<RacSyntheticPortfolioCashSqlStore.MonthReference> CopyMonthAsync(
        Fixture first,Fixture second,MonthSample sample)
    {
        var id=await first.Store().SaveAsync(sample.Snapshot,default);
        using var bytes=new MemoryStream();
        await first.Store().ExportAsync(id,bytes,default);
        bytes.Position=0;
        Assert.Equal(id,await second.Store().ImportAsync(id,bytes,default));
        Assert.Equal(Bytes(sample.Snapshot),Bytes(await second.Store().LoadAsync(id,default)));
        return new(id,sample.Declaration);
    }

    private static void NoAuthority(Bridge.BoundReport result)
    {
        Assert.False(result.IndependentEvidenceAuthenticated);
        Assert.False(result.Continuity.TradingAuthorized);
        Assert.False(result.Continuity.TransferAuthorized);
        Assert.False(result.Continuity.SpendingAuthorized);
        Assert.False(result.Continuity.CustodyVerified);
        Assert.False(result.Continuity.RealBalancesVerified);
        Assert.False(result.Continuity.ReturnGuaranteed);
    }

    [Fact]
    public async Task Exact_monthly_bindings_replay_from_independent_disposable_database()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var first=await Fixture.CreateAsync();
        await using var second=await Fixture.CreateAsync();
        var months=Months();
        var jan=await CopyMonthAsync(first,second,months.First);
        var feb=await CopyMonthAsync(first,second,months.Second);
        var expected=Bridge.Evaluate(months.Request,[new(months.First.Snapshot,jan.DeclaredMonth),new(months.Second.Snapshot,feb.DeclaredMonth)]);
        var actual=await second.Store().ReviewContinuityAsync(months.Request,[feb,jan],default);
        Assert.True(actual.Continuity.Reconciled);
        Assert.Equal(expected.BindingSha256,actual.BindingSha256);
        Assert.Equal(expected.Continuity.EvidenceSha256,actual.Continuity.EvidenceSha256);
        Assert.Equal(new[]{jan.SnapshotSha256,feb.SnapshotSha256},actual.Months.Select(m=>m.SnapshotSha256));
        Assert.Equal(320L,Assert.Single(actual.Continuity.Currencies,c=>c.Currency=="BRL").ClosingMinorUnits);
        Assert.Equal(0L,Assert.Single(actual.Continuity.Currencies,c=>c.Currency=="USD").ClosingMinorUnits);
        NoAuthority(actual);
        Assert.Equal(Bytes(months.First.Snapshot),Bytes(await second.Store().LoadAsync(jan.SnapshotSha256,default)));
        Assert.Equal(Bytes(months.Second.Snapshot),Bytes(await second.Store().LoadAsync(feb.SnapshotSha256,default)));
        Assert.Equal(2L,await first.CountAsync());
        Assert.Equal(2L,await second.CountAsync());
    }

    [Fact]
    public async Task Compensating_month_and_unbound_receipt_are_not_accepted_from_sql()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var months=Months(compensated:true);
        var jan=new RacSyntheticPortfolioCashSqlStore.MonthReference(await db.Store().SaveAsync(months.First.Snapshot,default),months.First.Declaration);
        var feb=new RacSyntheticPortfolioCashSqlStore.MonthReference(await db.Store().SaveAsync(months.Second.Snapshot,default),months.Second.Declaration);
        var result=await db.Store().ReviewContinuityAsync(months.Request,[jan,feb],default);
        Assert.False(result.Continuity.Reconciled);
        Assert.Contains("ACCOUNT_CONTINUITY_MISMATCH",result.Continuity.Findings);
        Assert.Null(result.BindingSha256);
        Assert.Empty(result.Months);
        NoAuthority(result);
        var altered=jan with{DeclaredMonth=jan.DeclaredMonth with{Movements=[
            Assert.Single(jan.DeclaredMonth.Movements) with{BookedUtc=At.AddDays(6)}]}};
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ReviewContinuityAsync(months.Request,[altered,feb],default));
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ReviewContinuityAsync(months.Request,[jan,feb with{SnapshotSha256=new string('F',64)}],default));
        Assert.Equal(Bytes(months.First.Snapshot),Bytes(await db.Store().LoadAsync(jan.SnapshotSha256,default)));
        Assert.Equal(Bytes(months.Second.Snapshot),Bytes(await db.Store().LoadAsync(feb.SnapshotSha256,default)));
        Assert.Equal(2L,await db.CountAsync());
    }

    [Fact]
    public async Task Invalid_or_cancelled_continuity_selection_never_opens_a_connection()
    {
        var months=Months();var opens=0;
        var store=new RacSyntheticPortfolioCashSqlStore(()=>{opens++;throw new InvalidOperationException("Unexpected fixture connection");});
        var jan=new RacSyntheticPortfolioCashSqlStore.MonthReference(months.First.Snapshot.SnapshotSha256,months.First.Declaration);
        var feb=new RacSyntheticPortfolioCashSqlStore.MonthReference(months.Second.Snapshot.SnapshotSha256,months.Second.Declaration);
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ReviewContinuityAsync(months.Request,[jan],default));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ReviewContinuityAsync(months.Request,[jan,jan],default));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ReviewContinuityAsync(months.Request,[jan,feb with{SnapshotSha256="invalid"}],default));
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ReviewContinuityAsync(months.Request,[jan,feb],cancellation.Token));
        Assert.Equal(0,opens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Continuity_export_matches_restored_fixture_and_preserves_blocked_report(bool compensated)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var origin=await Fixture.CreateAsync();
        await using var db=await Fixture.CreateAsync();
        var months=Months(compensated);
        var jan=await CopyMonthAsync(origin,db,months.First);
        var feb=await CopyMonthAsync(origin,db,months.Second);
        var expected=await db.Store().ReviewContinuityAsync(months.Request,[jan,feb],default);
        using var output=new MemoryStream();
        await db.Store().ExportContinuityJsonAsync(months.Request,[feb,jan],output,default);
        var bytes=output.ToArray();
        using var doc=JsonDocument.Parse(bytes);
        var root=doc.RootElement;
        Assert.Equal("RAC_SYNTHETIC_CASH_CONTINUITY_EXPORT_V1",root.GetProperty("Schema").GetString());
        Assert.Equal("SYNTHETIC_ONLY",root.GetProperty("Scope").GetString());
        var report=root.GetProperty("Report");
        Assert.Equal(JsonSerializer.Serialize(expected),report.GetRawText());
        foreach(var raw in new[]{"SYNTH_ACCOUNT","synth_account","statement-jan","movement-jan","source,account"})
            Assert.DoesNotContain(raw,Encoding.UTF8.GetString(bytes));
        if(compensated)
        {
            Assert.Null(expected.BindingSha256);
            Assert.Empty(expected.Months);
            Assert.Contains("ACCOUNT_CONTINUITY_MISMATCH",expected.Continuity.Findings);
        }
        else Assert.True(expected.Continuity.Reconciled);
        NoAuthority(expected);
        using var repeat=new MemoryStream();
        await db.Store().ExportContinuityJsonAsync(months.Request,[jan,feb],repeat,default);
        Assert.Equal(bytes,repeat.ToArray());
        Assert.Equal(Bytes(months.First.Snapshot),Bytes(await db.Store().LoadAsync(jan.SnapshotSha256,default)));
        Assert.Equal(Bytes(months.Second.Snapshot),Bytes(await db.Store().LoadAsync(feb.SnapshotSha256,default)));
        Assert.Equal(2,await db.CountAsync());
        var fixtureName=compensated?"portfolio-cash-continuity-blocked-v1.json":"portfolio-cash-continuity-v1.json";
        string fixture;
        try{fixture=FixturePath("docs","fixtures",fixtureName);}
        catch(FileNotFoundException){Assert.Fail(fixtureName+" exact generated Base64: "+Convert.ToBase64String(bytes));return;}
        Assert.Equal(File.ReadAllBytes(fixture),bytes);
    }

    [Fact]
    public async Task Continuity_export_never_writes_on_invalid_selection_or_destination()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var months=Months();
        var jan=new RacSyntheticPortfolioCashSqlStore.MonthReference(await db.Store().SaveAsync(months.First.Snapshot,default),months.First.Declaration);
        var missing=new RacSyntheticPortfolioCashSqlStore.MonthReference(months.Second.Snapshot.SnapshotSha256,months.Second.Declaration);
        using var empty=new MemoryStream();
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ExportContinuityJsonAsync(months.Request,[jan,missing],empty,default));
        Assert.Equal(0L,empty.Length);
        using var existing=new MemoryStream(new byte[]{42});
        int opened=0;
        var inaccessible=new RacSyntheticPortfolioCashSqlStore(()=>{opened++;throw new InvalidOperationException();});
        await Assert.ThrowsAsync<ArgumentException>(()=>inaccessible.ExportContinuityJsonAsync(months.Request,[jan,missing],existing,default));
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>inaccessible.ExportContinuityJsonAsync(months.Request,[jan,missing],empty,cancellation.Token));
        Assert.Equal(0,opened);
        Assert.Equal(0L,empty.Length);
        Assert.Equal(0,opened);
        Assert.Equal(new byte[]{42},existing.ToArray());
        Assert.Equal(Bytes(months.First.Snapshot),Bytes(await db.Store().LoadAsync(jan.SnapshotSha256,default)));
        Assert.Equal(1,await db.CountAsync());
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