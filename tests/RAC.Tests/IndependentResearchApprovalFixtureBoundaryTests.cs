using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class IndependentResearchApprovalFixtureBoundaryTests
{
    // In-memory metadata only. No network, SQL connection or command can run.
    private sealed class FakeConnection(string database,string catalog,string source):DbConnection
    {
        public int CommandAttempts;
        [AllowNull] public override string ConnectionString { get;set; }=$"Server={source};Database={catalog};Integrated Security=true;Pooling=false";
        public override string Database=>database;
        public override string DataSource=>source;
        public override string ServerVersion=>"16.0";
        public override ConnectionState State=>ConnectionState.Open;
        public override void Open(){ } // Never opens a network connection.
        public override void Close(){ }
        public override void ChangeDatabase(string databaseName)=>throw new InvalidOperationException("Fake database change denied.");
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)=>new FakeTransaction(this,isolationLevel);
        protected override DbCommand CreateDbCommand()
        {
            CommandAttempts++;
            throw new InvalidOperationException("FAKE SQL attempt: no commands may be constructed.");
        }
    }
    private sealed class FakeTransaction(DbConnection connection,IsolationLevel level):DbTransaction
    {
        public override IsolationLevel IsolationLevel=>level;
        protected override DbConnection DbConnection=>connection;
        public override void Commit(){ }
        public override void Rollback(){ }
    }
    private static (IndependentResearchHumanApproval.Evidence Approval,IReadOnlyList<IndependentResearchGate.Evidence> Rows,DateTimeOffset Now) Evidence()
    {
        var now=new DateTimeOffset(2027,6,1,0,0,0,TimeSpan.Zero);
        var rows=Enumerable.Range(0,6).SelectMany(i=>new[]{.0015m,.003m}
            .Select(cost=>new IndependentResearchGate.Evidence(new DateOnly(2026,12,1).AddMonths(i),cost,6,30,10,1,false))).ToArray();
        return (new(Guid.NewGuid(),"synthetic-reviewer",IndependentResearchHumanApproval.Digest("synthetic-cohort",rows),now),rows,now);
    }

    [Theory]
    [InlineData("not-guid")]
    [InlineData("zero-guid")]
    [InlineData("uppercase-guid")]
    [InlineData("dashed-guid")]
    [InlineData("catalog-mismatch")]
    [InlineData("wrong-source")]
    public async Task Invalid_fixture_metadata_never_constructs_a_sql_command(string fault)
    {
        var prefix="RAC_RESEARCH_APPROVAL_TEST_";
        var current=prefix+Guid.NewGuid().ToString("N");
        var source=@"(localdb)\MSSQLLocalDB";
        var database=fault switch{
            "not-guid"=>prefix+"notguid",
            "zero-guid"=>prefix+new string('0',32),
            "uppercase-guid"=>prefix+new string('A',32),
            "dashed-guid"=>prefix+"11111111-2222-3333-4444-555555555555",
            _=>current
        };
        var catalog=fault=="catalog-mismatch"?prefix+Guid.NewGuid().ToString("N"):database;
        if(fault=="wrong-source")source=@"(localdb)\NEVER_CONNECT";
        using var connection=new FakeConnection(database,catalog,source);
        using var db=new RacDbContext(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var e=Evidence();
        var failure=await Record.ExceptionAsync(()=>IndependentResearchApprovalStore.ConsumeAsync(db,e.Approval,
            "synthetic-reviewer",true,"synthetic-cohort",e.Rows,e.Now));
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(0,connection.CommandAttempts);
        Assert.DoesNotContain("FAKE SQL",failure!.Message,StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadCommitted_cannot_consume_even_valid_synthetic_evidence()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESEARCH_APPROVAL_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True;Pooling=false").Options;
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE rac.ResearchApprovalUses (ApprovalId uniqueidentifier PRIMARY KEY, Reviewer nvarchar(100) NOT NULL, CohortDigest nvarchar(64) NOT NULL, ConsumedUtc datetimeoffset NOT NULL)");
            var e=Evidence();
            await using(var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(()=>IndependentResearchApprovalStore.ConsumeAsync(db,e.Approval,
                    "synthetic-reviewer",true,"synthetic-cohort",e.Rows,e.Now));
                await tx.RollbackAsync();
            }
            Assert.Equal(0,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM rac.ResearchApprovalUses").SingleAsync());
            Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
