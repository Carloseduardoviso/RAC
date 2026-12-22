using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Security.Claims;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingAssessmentIdempotencySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class Clock(DateTimeOffset now):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>now;
    }

    [Fact]
    public async Task ReplayRejectsConflictingPersistedMetadataAndPreservesOriginalValidDeclaration()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_TRAINING_IDEMPOTENCY_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=factory.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            const string member="fixture-audit-member",other="fixture-audit-other";
            RacOrganizationMember Member(string id)=>new(){Id=id,Name="Fixture",Role="AUDIT",ReportsTo="carlos",
                State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
            db.OrganizationMembers.AddRange(Member(member),Member(other));
            var reviewer=new RacUser{UserName="fixture-training-retry",NormalizedUserName="FIXTURE-TRAINING-RETRY",
                Role=RacRoles.RiskReviewer,PasswordHash="synthetic"};
            db.Users.Add(reviewer);await db.SaveChangesAsync();
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{
                new Claim(ClaimTypes.NameIdentifier,reviewer.Id.ToString("D")),
                new Claim(ClaimTypes.Name,reviewer.UserName),new Claim(ClaimTypes.Role,reviewer.Role)
            },"isolated-fixture"));
            var plan=RacOrganizationTrainingPolicy.Create(member,"AUDIT");
            var now=DateTimeOffset.UtcNow.AddMinutes(-5);
            RacOrganizationTrainingPolicy.Observation[] Observations(int index)=>[
                new(plan.RequiredModules[0],index.ToString("X64"),false,now.AddMinutes(-1),plan.PlanId)
            ];
            var store=new RacOrganizationTrainingAssessmentStore(factory,new Clock(now));
            var evidence=Observations(1);
            var valid=await store.RecordAsync(principal,member,evidence,default);
            Assert.True(valid.Created);
            var lateStore=new RacOrganizationTrainingAssessmentStore(factory,new Clock(now.AddMinutes(2)));
            var repeated=await lateStore.RecordAsync(principal,member,evidence,default);
            Assert.False(repeated.Created);
            Assert.Equal(valid.AssessmentSha256,repeated.AssessmentSha256);
            Assert.False(repeated.ActivationAuthorized);Assert.False(repeated.TradingAuthorized);
            var original=await db.OrganizationTrainingAssessments.AsNoTracking().SingleAsync();
            Assert.Equal(now,original.RecordedUtc);

            // A valid V1 envelope may be inserted alongside inconsistent metadata
            // because append-only protection is not a guarantee about INSERT.
            // All tampering here is confined to a randomly named disposable SQL DB.
            var variants=new Action<RacOrganizationTrainingAssessmentRecord>[]{
                x=>x.MemberId=other,
                x=>x.PlanId=new string('F',64),
                x=>x.RecordedUtc=now.AddMinutes(1),
                x=>x.RecordedUtc=now.AddMinutes(-2)
            };
            var conflictingHashes=new List<string>();
            for(int i=0;i<variants.Length;i++)
            {
                var observations=Observations(i+2);
                var canonical=RacOrganizationTrainingDeclarationIntegrity.Create(plan,reviewer.Id,observations,now);
                var row=new RacOrganizationTrainingAssessmentRecord{AssessmentSha256=canonical.AssessmentSha256,
                    MemberId=member,PlanId=plan.PlanId,SubmittedById=reviewer.Id,
                    AssessmentStatus=canonical.AssessmentStatus,VerificationStatus="DECLARED_UNVERIFIED",
                    EvidenceJson=canonical.EvidenceJson,RecordedUtc=now};
                variants[i](row);
                db.OrganizationTrainingAssessments.Add(row);
                await db.SaveChangesAsync();
                conflictingHashes.Add(row.AssessmentSha256);
            }
            for(int i=0;i<variants.Length;i++)
            {
                var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>
                    store.RecordAsync(principal,member,Observations(i+2),default));
                Assert.Equal("Training evidence conflict.",error.Message);
                Assert.Equal(1+variants.Length,await db.OrganizationTrainingAssessments.CountAsync());
            }

            var persisted=await db.OrganizationTrainingAssessments.AsNoTracking().OrderBy(x=>x.AssessmentSha256).ToListAsync();
            Assert.Equal(1+variants.Length,persisted.Count);
            Assert.Equal(now,persisted.Single(x=>x.AssessmentSha256==valid.AssessmentSha256).RecordedUtc);
            Assert.Equal(other,persisted.Single(x=>x.AssessmentSha256==conflictingHashes[0]).MemberId);
            Assert.Equal(new string('F',64),persisted.Single(x=>x.AssessmentSha256==conflictingHashes[1]).PlanId);
            Assert.Equal(now.AddMinutes(1),persisted.Single(x=>x.AssessmentSha256==conflictingHashes[2]).RecordedUtc);
            Assert.Equal(now.AddMinutes(-2),persisted.Single(x=>x.AssessmentSha256==conflictingHashes[3]).RecordedUtc);
            Assert.All(await db.OrganizationMembers.AsNoTracking().Where(x=>x.Id==member||x.Id==other).ToListAsync(),
                x=>Assert.Equal("REGISTERED",x.State));
            Assert.Empty(await db.AgentCredentials.ToListAsync());
            Assert.Empty(await db.OrganizationComputeReservations.ToListAsync());
            Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
