using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationSuccessionTrainingIntegritySqlTests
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
    public async Task LatestMalformedOrAmbiguousDeclarationBlocksSuccessionWithoutChangingMembership()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_SUCCESSION_TRAINING_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=factory.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            const string outgoing="fixture-audit-outgoing",candidate="fixture-audit-candidate",child="fixture-audit-child";
            RacOrganizationMember Member(string id,string supervisor)=>new(){Id=id,Name="Fixture",
                Role="AUDIT",ReportsTo=supervisor,State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
            db.OrganizationMembers.AddRange(Member(outgoing,"carlos"),Member(candidate,"carlos"),Member(child,outgoing));
            var reviewer=new RacUser{UserName="fixture-review",NormalizedUserName="FIXTURE-REVIEW",
                PasswordHash="synthetic",Role=RacRoles.RiskReviewer};
            db.Users.Add(reviewer);await db.SaveChangesAsync();
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,reviewer.Id.ToString("D")),
                new Claim(ClaimTypes.Name,reviewer.UserName),new Claim(ClaimTypes.Role,reviewer.Role)},"isolated-fixture"));
            var reader=new RacOrganizationSuccessionReader(factory);
            var initial=await reader.ReadAsync(outgoing,candidate,default);
            Assert.Equal("CONTINUITY_EVIDENCE_REQUIRED",initial.Reason);
            Assert.Single(initial.ProposedReassignments);
            var plan=RacOrganizationTrainingPolicy.Create(candidate,"AUDIT");
            var earlier=DateTimeOffset.UtcNow.AddMinutes(-5);
            var valid=await new RacOrganizationTrainingAssessmentStore(factory,new Clock(earlier)).RecordAsync(principal,candidate,
                [new(plan.RequiredModules[0],new string('A',64),false,earlier.AddSeconds(-1),plan.PlanId)],default);
            var after=await reader.ReadAsync(outgoing,candidate,default);
            Assert.Equal("RETRAINING_REQUIRED",after.LatestTrainingDeclarationStatus);
            Assert.Equal("CONTINUITY_EVIDENCE_REQUIRED",after.Reason);
            Assert.Single(after.ProposedReassignments);
            Assert.NotEqual(initial.EvidenceSha256,after.EvidenceSha256);
            var later=earlier.AddMinutes(1);
            // Direct INSERT only in disposable fixture to prove append-only != integrity.
            db.OrganizationTrainingAssessments.Add(new RacOrganizationTrainingAssessmentRecord{
                MemberId=candidate,PlanId=plan.PlanId,SubmittedById=reviewer.Id,
                AssessmentStatus="INDEPENDENT_REVIEW_REQUIRED",VerificationStatus="DECLARED_UNVERIFIED",
                EvidenceJson="{\"malformed\":\"PRIVATE_FIXTURE_CONTENT\"}",AssessmentSha256=new string('B',64),RecordedUtc=later});
            await db.SaveChangesAsync();
            var invalid=await reader.ReadAsync(outgoing,candidate,default);
            Assert.Equal("INVALID_DECLARATION",invalid.LatestTrainingDeclarationStatus);
            Assert.Equal("SUCCESSOR_TRAINING_EVIDENCE_INVALID",invalid.Reason);
            Assert.Empty(invalid.ProposedReassignments);
            Assert.NotEqual(after.EvidenceSha256,invalid.EvidenceSha256);
            Assert.DoesNotContain("PRIVATE_FIXTURE_CONTENT",System.Text.Json.JsonSerializer.Serialize(invalid));

            // Two distinct valid declarations at the same latest time are ambiguous.
            var latest=earlier.AddMinutes(2);
            var store=new RacOrganizationTrainingAssessmentStore(factory,new Clock(latest));
            await store.RecordAsync(principal,candidate,
                [new(plan.RequiredModules[0],new string('C',64),false,latest.AddSeconds(-1),plan.PlanId)],default);
            await store.RecordAsync(principal,candidate,
                [new(plan.RequiredModules[0],new string('D',64),true,latest.AddSeconds(-1),plan.PlanId)],default);
            var ambiguous=await reader.ReadAsync(outgoing,candidate,default);
            Assert.Equal("AMBIGUOUS_DECLARATION",ambiguous.LatestTrainingDeclarationStatus);
            Assert.Equal("SUCCESSOR_TRAINING_EVIDENCE_INVALID",ambiguous.Reason);
            Assert.Empty(ambiguous.ProposedReassignments);
            Assert.False(ambiguous.MemoryContinuityVerified);Assert.False(ambiguous.SuccessorHomologated);
            Assert.False(ambiguous.TransferAuthorized);Assert.False(ambiguous.ActivationAuthorized);
            Assert.False(ambiguous.DeactivationAuthorized);Assert.False(ambiguous.TradingAuthorized);
            Assert.NotEqual(invalid.EvidenceSha256,ambiguous.EvidenceSha256);
            Assert.Equal(4,await db.OrganizationTrainingAssessments.CountAsync());
            Assert.Equal(outgoing,(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==child)).ReportsTo);
            Assert.All(await db.OrganizationMembers.AsNoTracking().Where(x=>x.Id==outgoing||x.Id==candidate||x.Id==child).ToListAsync(),x=>Assert.Equal("REGISTERED",x.State));
            Assert.Empty(await db.AgentCredentials.ToListAsync());
            Assert.Empty(await db.OrganizationComputeReservations.ToListAsync());
            Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
