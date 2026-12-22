using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;
public sealed class RacOrganizationTrainingAssessmentStoreSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    [Fact]
    public async Task AuthenticatedDeclarationsRetainFailuresAndNeverAuthorizeActivation()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_TRAINING_ASSESS_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20261222184309_OrganizationTrainingAssessmentAudit");
            var owner=new RacUser{UserName="review-test",NormalizedUserName="REVIEW-TEST",PasswordHash="synthetic",Role=RacRoles.RiskReviewer};
            var operatorUser=new RacUser{UserName="operator-test",NormalizedUserName="OPERATOR-TEST",PasswordHash="synthetic",Role=RacRoles.Operator};
            db.Users.AddRange(owner,operatorUser);await db.SaveChangesAsync();
            ClaimsPrincipal Principal(RacUser user)=>new(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,user.Id.ToString("D")),
                new Claim(ClaimTypes.Name,user.UserName),new Claim(ClaimTypes.Role,user.Role)},"isolated-test"));
            var store=new RacOrganizationTrainingAssessmentStore(factory,TimeProvider.System);
            var plan=RacOrganizationTrainingPolicy.Create("gabriel","QUANTITATIVE_RESEARCH");
            var now=DateTimeOffset.UtcNow.AddSeconds(-1);
            var observations=plan.RequiredModules.Select((module,i)=>new RacOrganizationTrainingPolicy.Observation(module,
                (i+1).ToString("X64"),i!=0,now,plan.PlanId)).ToArray();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.RecordAsync(new ClaimsPrincipal(),"gabriel",observations,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.RecordAsync(Principal(operatorUser),"gabriel",observations,default));
            var first=await store.RecordAsync(Principal(owner),"gabriel",observations,default);
            Assert.True(first.Created);
            Assert.Equal("DECLARED_UNVERIFIED",first.VerificationStatus);
            Assert.Equal("RETRAINING_REQUIRED",first.AssessmentStatus);
            Assert.False(first.ActivationAuthorized);
            Assert.False(first.TradingAuthorized);
            var repeat=await store.RecordAsync(Principal(owner),"gabriel",observations.Reverse().ToArray(),default);
            Assert.False(repeat.Created);
            Assert.Equal(first.AssessmentSha256,repeat.AssessmentSha256);
            var passed=observations.Select(x=>x with {Passed=true,EvidenceSha256=new string('A',63)+x.EvidenceSha256[^1]}).ToArray();
            var second=await store.RecordAsync(Principal(owner),"gabriel",passed,default);
            Assert.Equal("INDEPENDENT_REVIEW_REQUIRED",second.AssessmentStatus);
            Assert.False(second.ActivationAuthorized);
            Assert.Equal(2,await db.OrganizationTrainingAssessments.CountAsync());
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.OrganizationTrainingAssessments WHERE AssessmentSha256={first.AssessmentSha256}"));
            Assert.Equal("REGISTERED",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id=="gabriel")).State);
            var applied=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.EndsWith("_OrganizationTrainingAssessmentAudit",applied[^1]);
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(applied[^2]));
            Assert.Equal(2,await db.OrganizationTrainingAssessments.CountAsync());
            owner.Enabled=false;await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.RecordAsync(Principal(owner),"gabriel",passed,default));
            Assert.Empty(await db.TestnetOrders.ToListAsync());Assert.Empty(await db.Orders.ToListAsync());
        }
        finally{await using var cleanup=factory.CreateDbContext();await cleanup.Database.EnsureDeletedAsync();}
    }
}
