using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class IndependentResearchApprovalStoreTests
{
    [Fact]
    public async Task ApprovalConsumptionIsAtomicAndCannotBeReplayed()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESEARCH_APPROVAL_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE rac.ResearchApprovalUses (ApprovalId uniqueidentifier PRIMARY KEY, Reviewer nvarchar(100) NOT NULL, CohortDigest nvarchar(64) NOT NULL, ConsumedUtc datetimeoffset NOT NULL)");
            var now=new DateTimeOffset(2027,6,1,0,0,0,TimeSpan.Zero);
            var rows=Enumerable.Range(0,6).SelectMany(i=>new[]{.0015m,.003m}.Select(c=>new IndependentResearchGate.Evidence(new DateOnly(2026,12,1).AddMonths(i),c,6,30,10,1,false))).ToArray();
            var approval=new IndependentResearchHumanApproval.Evidence(Guid.NewGuid(),"reviewer",IndependentResearchHumanApproval.Digest("cohort",rows),now);
            Task<IndependentResearchHumanApproval.Receipt> Consume(bool authorized=true)=>IndependentResearchApprovalStore.ConsumeAsync(db,approval,"reviewer",authorized,"cohort",rows,now);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>Consume());
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(()=>Consume(false));
                Assert.False((await Consume()).TradingAuthorized);
                await tx.RollbackAsync();
            }
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                Assert.False((await Consume()).TradingAuthorized);
                await tx.CommitAsync();
            }
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                var ex=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>Consume());
                Assert.Equal(2627,ex.Number);
                await tx.RollbackAsync();
            }
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
