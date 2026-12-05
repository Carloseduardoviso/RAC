using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Application;
using RAC.Infrastructure;
namespace RAC.Tests;
public class PaperRecoveryRehearsalTests
{
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public async Task RehearsalRejectsRunningUnlockedOrEnabledTestnetWithoutMutation(
        bool running,bool locked,bool testnetEnabled)
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_RECOVERY_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            long positionId;
            PaperRecoveryApproval.Evidence approval;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TABLE rac.RecoveryApprovalUses (ApprovalId uniqueidentifier PRIMARY KEY, Reviewer nvarchar(100) NOT NULL, PositionId bigint NOT NULL, ConsumedUtc datetimeoffset NOT NULL)");
                db.PaperAccounts.Add(new PaperAccount{
                    Id=1,CashBrl=80m,Running=running,RiskLocked=locked,RiskReason="test"});
                var position=new PaperPosition{
                    Symbol="DOTUSDT",Quantity=5m,EntryPriceBrl=4m,EntryFeeBrl=.02m,
                    StopPriceBrl=3.9m,LastPriceBrl=4m};
                db.PaperPositions.Add(position);
                db.TestnetExecutionStates.Add(new TestnetExecutionState{Id=1,Enabled=testnetEnabled});
                await db.SaveChangesAsync();
                positionId=position.Id;
                var version=Convert.ToBase64String((await db.PaperAccounts.SingleAsync()).RowVersion);
                approval=new("isolated-test",positionId,"DOTUSDT",version,DateTimeOffset.UtcNow,Guid.NewGuid());
            }
            await using(var db=new RacDbContext(options))
                await Assert.ThrowsAsync<InvalidOperationException>(()=>
                    PaperRecoveryRehearsal.ApplyAsync(db,positionId,.6m,6m,
                        DateTimeOffset.UtcNow,"isolated-test",approval:approval,authorized:true));
            await using(var verify=new RacDbContext(options))
            {
                var account=await verify.PaperAccounts.AsNoTracking().SingleAsync();
                Assert.Equal(80m,account.CashBrl);
                Assert.Equal(running,account.Running);
                Assert.Equal(locked,account.RiskLocked);
                Assert.Single(await verify.PaperPositions.ToArrayAsync());
                Assert.Empty(await verify.PaperFills.ToArrayAsync());
                Assert.Empty(await verify.AuditEvents.ToArrayAsync());
                Assert.Equal(0,await verify.Database.SqlQueryRaw<int>(
                    "SELECT COUNT(*) AS Value FROM rac.RecoveryApprovalUses").SingleAsync());
            }
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtomicCloseAndDuplicateRejected(bool concurrent)
    {
        if(!OperatingSystem.IsWindows())return;
        var name="RAC_RECOVERY_TEST_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+name+";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            long id;
            PaperRecoveryApproval.Evidence approval;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                await db.Database.ExecuteSqlRawAsync("CREATE TABLE rac.RecoveryApprovalUses (ApprovalId uniqueidentifier PRIMARY KEY, Reviewer nvarchar(100) NOT NULL, PositionId bigint NOT NULL, ConsumedUtc datetimeoffset NOT NULL)");
                db.PaperAccounts.Add(new PaperAccount{CashBrl=80,Running=false,RiskLocked=true,RiskReason="review"});
                var pos=new PaperPosition{Symbol="DOTUSDT",Quantity=5,EntryPriceBrl=4,EntryFeeBrl=.02m,StopPriceBrl=3.9m,LastPriceBrl=4,SignalClosedUtc=DateTimeOffset.UtcNow.AddMinutes(-10)};
                db.PaperPositions.Add(pos);await db.SaveChangesAsync();id=pos.Id;
                approval=new("isolated-test",id,pos.Symbol,Convert.ToBase64String((await db.PaperAccounts.SingleAsync()).RowVersion),DateTimeOffset.UtcNow,Guid.NewGuid());
            }
            await using(var db=new RacDbContext(options))
                await Assert.ThrowsAsync<InvalidOperationException>(()=>PaperRecoveryRehearsal.ApplyAsync(db,id,.6m,6,DateTimeOffset.UtcNow,""));
            await using(var db=new RacDbContext(options))
                await Assert.ThrowsAsync<InvalidOperationException>(()=>PaperRecoveryRehearsal.ApplyAsync(db,id,.7m,6,DateTimeOffset.UtcNow,"isolated-test",approval:approval,authorized:true));
            await using(var db=new RacDbContext(options))
            {
                Assert.Equal(80m,(await db.PaperAccounts.SingleAsync()).CashBrl);
                Assert.Single(await db.PaperPositions.ToListAsync());
                Assert.Empty(await db.PaperFills.ToListAsync());
                Assert.Empty(await db.AuditEvents.ToListAsync());
                Assert.Equal(0,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM rac.RecoveryApprovalUses").SingleAsync());
            }
            await using(var db=new RacDbContext(options))
                await Assert.ThrowsAsync<InvalidOperationException>(()=>PaperRecoveryRehearsal.ApplyAsync(db,id,.6m,6,DateTimeOffset.UtcNow,"isolated-test"));
            await using(var db=new RacDbContext(options))
                await Assert.ThrowsAsync<InvalidOperationException>(()=>PaperRecoveryRehearsal.ApplyAsync(db,id,.6m,6,DateTimeOffset.UtcNow,"isolated-test",approval:approval,authorized:false));
            // Force a database failure during SaveChanges, after recovery mutations are staged.
            await using(var db=new RacDbContext(options))
            {
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE rac.AuditEvents ADD CONSTRAINT CK_RecoveryTest_Reject CHECK (EventType <> 'PAPER_RECOVERY_REHEARSAL')");
                await Assert.ThrowsAsync<DbUpdateException>(()=>PaperRecoveryRehearsal.ApplyAsync(db,id,.6m,6,DateTimeOffset.UtcNow,"isolated-test",approval:approval,authorized:true));
            }
            await using(var db=new RacDbContext(options))
            {
                Assert.Equal(80m,(await db.PaperAccounts.SingleAsync()).CashBrl);
                Assert.Single(await db.PaperPositions.ToListAsync());
                Assert.Empty(await db.PaperFills.ToListAsync());
                Assert.Empty(await db.AuditEvents.ToListAsync());
                Assert.Equal(0,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM rac.RecoveryApprovalUses").SingleAsync());
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE rac.AuditEvents DROP CONSTRAINT CK_RecoveryTest_Reject");
            }
            var services=new ServiceCollection();
            services.AddLogging();
            services.AddRacAuthentication(true);
            using var provider=services.BuildServiceProvider();
            using var scope=provider.CreateScope();
            var tokens=new PaperRecoveryTokenService(scope.ServiceProvider.GetRequiredService<IAuthorizationService>(),new EphemeralDataProtectionProvider());
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.Name,"isolated-test"),new Claim(ClaimTypes.Role,RacRoles.RiskReviewer)},"test"));
            var token=await tokens.IssueAsync(principal,id,"DOTUSDT",approval.AccountVersion,DateTimeOffset.UtcNow);
            var rehearsal=new PaperRecoveryTokenRehearsal(tokens);
            if(concurrent)
            {
                async Task<bool> Attempt()
                {
                    await using var db=new RacDbContext(options);
                    try { await rehearsal.ApplyAsync(db,token,principal,id,.6m,6,DateTimeOffset.UtcNow); return true; }
                    catch(InvalidOperationException) { return false; }
                    catch(DbUpdateException) { return false; }
                    catch(Microsoft.Data.SqlClient.SqlException e) when(e.Number==1205) { return false; }
                }
                var results=await Task.WhenAll(Attempt(),Attempt());
                Assert.Single(results,x=>x);
            }
            else
            {
                await using var db=new RacDbContext(options);
                await rehearsal.ApplyAsync(db,token,principal,id,.6m,6,DateTimeOffset.UtcNow);
            }
            await using(var db=new RacDbContext(options))
                await Assert.ThrowsAsync<InvalidOperationException>(()=>PaperRecoveryRehearsal.ApplyAsync(db,id,.6m,6,DateTimeOffset.UtcNow,"isolated-test",approval:approval,authorized:true));
            await using(var db=new RacDbContext(options))
            {
                var a=await db.PaperAccounts.SingleAsync();
                Assert.True(a.RiskLocked);Assert.False(a.Running);Assert.Equal("review",a.RiskReason);
                Assert.Equal(97.973009m,a.CashBrl);Assert.Equal(a.CashBrl,a.LastEquityBrl);
                Assert.Empty(await db.PaperPositions.ToListAsync());
                Assert.Single(await db.PaperFills.ToListAsync());Assert.Single(await db.AuditEvents.ToListAsync());
                Assert.Equal(1,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM rac.RecoveryApprovalUses").SingleAsync());
                Assert.Empty(await db.TestnetOrders.ToListAsync());
            }
        }
        finally{await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();}
    }
}
