using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationHumanApprovalStoreSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    private static ClaimsPrincipal Principal(RacUser user)
        => new(new ClaimsIdentity(new[]{
            new Claim(ClaimTypes.NameIdentifier,user.Id.ToString()),
            new Claim(ClaimTypes.Name,user.UserName),
            new Claim(ClaimTypes.Role,user.Role)
        },"RacSession"));

    private static RacUser User(string name,string role)
        => new(){Id=Guid.NewGuid(),UserName=name,NormalizedUserName=name.ToUpperInvariant(),
            PasswordHash="not-a-real-password",Role=role,Enabled=true};

    [Fact]
    public async Task AuditDeclarationsAreAppendOnlyIdentityBoundAndNeverGrantPermissions()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_HUMAN_AUDIT_"+
            Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var owner=User("owner",RacRoles.Administrator);
        var research=User("research",RacRoles.RiskReviewer);
        var risk=User("risk",RacRoles.RiskReviewer);
        try
        {
            await using(var seed=new RacDbContext(options))
            {
                await seed.Database.MigrateAsync();
                seed.Users.AddRange(owner,research,risk);
                await seed.SaveChangesAsync();
            }
            var proposal=RacOrganizationFactory.Create("virtual-human-approval","Human approval","AUDIT");
            var store=new RacOrganizationHumanApprovalStore(new Factory(options));
            var declaration=new RacOrganizationHumanApprovalStore.Declaration(
                proposal,"OWNER","owner-evidence",true);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>
                store.RecordAsync(new ClaimsPrincipal(),declaration,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>
                store.RecordAsync(Principal(research),declaration,default));
            var first=await store.RecordAsync(Principal(owner),declaration,default);
            Assert.Equal("DECLARED_UNVERIFIED",first.VerificationStatus);
            Assert.False(first.RegistrationAuthorized);
            Assert.False(first.TradingAuthorized);
            var researchReceipt=await store.RecordAsync(Principal(research),
                new(proposal,"RESEARCH","research-evidence",true),default);
            var riskReceipt=await store.RecordAsync(Principal(risk),
                new(proposal,"RISK","risk-evidence",true),default);
            Assert.False(researchReceipt.RegistrationAuthorized);
            Assert.False(riskReceipt.TradingAuthorized);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>
                store.RecordAsync(Principal(owner),declaration,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>
                store.RecordAsync(Principal(risk),new(proposal,"RISK","owner-evidence",true),default));
            await using(var audit=new RacDbContext(options))
            {
                var rows=await audit.OrganizationHumanApprovals.AsNoTracking().OrderBy(x=>x.DeclaredRole).ToListAsync();
                Assert.Equal(3,rows.Count);
                Assert.All(rows,x=>Assert.Equal("DECLARED_UNVERIFIED",x.VerificationStatus));
                Assert.Single(rows.Select(x=>x.ProposalSha256).Distinct());
                Assert.Equal(3,rows.Select(x=>x.SubmittedById).Distinct().Count());
                await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>
                    audit.Database.ExecuteSqlRawAsync("DELETE FROM [rac].[OrganizationHumanApprovals]"));
                await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>
                    audit.Database.ExecuteSqlRawAsync("UPDATE [rac].[OrganizationHumanApprovals] SET [DeclaredApproved]=0"));
                var tracked=await audit.OrganizationHumanApprovals.SingleAsync(x=>x.Id==first.Id);
                tracked.DeclaredApproved=false;
                await Assert.ThrowsAsync<InvalidOperationException>(()=>audit.SaveChangesAsync());
                Assert.Empty(await audit.TestnetOrders.ToListAsync());
                Assert.Empty(await audit.Orders.ToListAsync());
            }
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
