using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacSyntheticCompetencyDeclarationIntegrationSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private static string Digest(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    [Fact]
    public async Task RecoveredDeclarationAndExplicitFictionalReviewRemainAdvisory()
    {
        if(!OperatingSystem.IsWindows())return;
        var database="RAC_COMPETENCY_DECLARE_FIXTURE_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+database+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        var now=new DateTimeOffset(2027,1,1,12,0,0,TimeSpan.Zero);
        const string memberId="demo-competency-member";
        const string reviewerId="demo-competency-reviewer";
        const string role="MARKET_DISCOVERY";
        const string reviewerRole="AUDIT";
        var plan=RacOrganizationTrainingPolicy.Create(memberId,role);
        var policy=Digest("fictional-policy-2027");
        // These are separate fixture declarations, not data derived from the
        // SQL observation's pass bit or an assertion about a real review.
        var criteria=plan.RequiredModules.Select(m=>new RacCompetencyCertification.Criterion(
            m,Digest("fictional-criterion-"+m),now.AddDays(-3),16)).ToArray();
        var practical=criteria.Select(c=>new RacCompetencyCertification.PracticalEvidence(
            c.ModuleId,plan.PlanId,policy,Digest("fictional-practice-"+c.ModuleId),c.CriterionSha256,
            now.AddDays(-2),"TRAINING_ISOLATED",16,16)).ToArray();
        var reviews=practical.Select(p=>new RacCompetencyCertification.Review(
            p.ModuleId,plan.PlanId,policy,reviewerId,p.EvidenceSha256,p.CriterionSha256,
            Digest("fictional-review-"+p.ModuleId),now.AddDays(-1),true)).ToArray();
        var nominations=criteria.Select(c=>new RacCompetencyTrainingReview.Nomination(
            c.ModuleId,plan.PlanId,policy,c.CriterionSha256,reviewerId,reviewerRole,
            now.AddDays(-3),Digest("fictional-nomination-"+c.ModuleId))).ToArray();
        var declared=practical.Select(p=>new RacOrganizationTrainingPolicy.Observation(
            p.ModuleId,p.EvidenceSha256,true,p.ObservedUtc,p.PlanId)).ToArray();
        try
        {
            Guid fixtureUserId;
            await using(var setup=factory.CreateDbContext())
            {
                await setup.GetService<IMigrator>().MigrateAsync("20261222184309_OrganizationTrainingAssessmentAudit");
                setup.OrganizationMembers.Add(new RacOrganizationMember{
                    Id=memberId,Name="Fictional competency member",Role=role,
                    ReportsTo="rebeca",State="REGISTERED",CreatedUtc=now.AddDays(-4)});
                var user=new RacUser{UserName="competency-fixture",NormalizedUserName="COMPETENCY-FIXTURE",
                    PasswordHash="synthetic-fixture-only",Role=RacRoles.RiskReviewer};
                setup.Users.Add(user);
                await setup.SaveChangesAsync();
                fixtureUserId=user.Id;
            }

            var store=new RacOrganizationTrainingAssessmentStore(factory,new FixtureClock(now));
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{
                new Claim(ClaimTypes.NameIdentifier,fixtureUserId.ToString("D")),
                new Claim(ClaimTypes.Name,"competency-fixture"),
                new Claim(ClaimTypes.Role,RacRoles.RiskReviewer)},"isolated-fixture"));
            var receipt=await store.RecordAsync(principal,memberId,declared,default);
            Assert.Equal("INDEPENDENT_REVIEW_REQUIRED",receipt.AssessmentStatus);
            Assert.Equal("DECLARED_UNVERIFIED",receipt.VerificationStatus);
            Assert.False(receipt.ActivationAuthorized);
            Assert.False(receipt.TradingAuthorized);

            await using var db=factory.CreateDbContext();
            var row=await db.OrganizationTrainingAssessments.AsNoTracking().SingleAsync();
            Assert.Equal(receipt.AssessmentSha256,row.AssessmentSha256);
            Assert.Equal(memberId,row.MemberId);
            Assert.Equal(plan.PlanId,row.PlanId);
            var inspected=RacOrganizationTrainingDeclarationIntegrity.Inspect(plan,row,now);
            Assert.True(inspected.DeclarationIntegrityVerified);
            Assert.False(inspected.OriginVerified);
            Assert.False(inspected.TrainingVerified);
            Assert.False(inspected.ActivationAuthorized);
            Assert.False(inspected.TradingAuthorized);
            // Deserialize only after the existing structural integrity check.
            using var json=JsonDocument.Parse(row.EvidenceJson);
            var recovered=json.RootElement.GetProperty("Observations")
                .Deserialize<RacOrganizationTrainingPolicy.Observation[]>()!;
            Assert.Equal(declared.OrderBy(x=>x.ModuleId,StringComparer.Ordinal),recovered);
            var members=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync();
            var roster=members.Select(x=>new RacCompetencyTrainingReview.RegistryMember(x.Id,x.Role,x.ReportsTo,x.State))
                // In-memory reviewer declaration only; no reviewer state is changed or persisted.
                .Append(new RacCompetencyTrainingReview.RegistryMember(reviewerId,reviewerRole,"ana","ACTIVE")).ToArray();

            RacCompetencyTrainingReview.Report Evaluate(RacCompetencyCertification.PracticalEvidence[] details,
                RacCompetencyCertification.Review[] explicitReviews,RacCompetencyTrainingReview.Nomination[] explicitNominations)
            {
                // The test joins explicit details to recovered observations by
                // the full declaration identity. It never creates details from
                // a Boolean pass, archive hash, or simulation result.
                var matched=details.Where(p=>recovered.Any(o=>o.PlanId==p.PlanId&&o.ModuleId==p.ModuleId&&
                    o.EvidenceSha256==p.EvidenceSha256&&o.ObservedUtc==p.ObservedUtc&&
                    o.Passed==(p.PassedChecks==p.EvaluatedChecks))).ToArray();
                return RacCompetencyTrainingReview.Evaluate(plan,policy,roster,criteria,matched,explicitReviews,
                    explicitNominations,TimeSpan.FromDays(30),now);
            }

            var declarationAlone=Evaluate([],[],[]);
            Assert.Equal("COMPETENCY_REVIEW_INCOMPLETE",declarationAlone.Status);
            Assert.All(declarationAlone.Modules,m=>Assert.Contains("MISSING_PRACTICAL_EVIDENCE",m.Reasons));
            AssertAdvisory(declarationAlone);

            var partial=Evaluate(practical[..^1],reviews,nominations);
            Assert.Equal("COMPETENCY_REVIEW_INCOMPLETE",partial.Status);
            Assert.Contains("MISSING_PRACTICAL_EVIDENCE",partial.Modules[^1].Reasons);
            AssertAdvisory(partial);

            var completeFixture=Evaluate(practical,reviews,nominations);
            Assert.Equal("DECLARED_COMPETENCY_REVIEW_READY",completeFixture.Status);
            Assert.All(completeFixture.Modules,m=>Assert.Empty(m.Reasons));
            AssertAdvisory(completeFixture);

            Assert.Equal(1,await db.OrganizationTrainingAssessments.CountAsync());
            Assert.Equal("REGISTERED",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==memberId)).State);
            Assert.False(await db.OrganizationMembers.AnyAsync(x=>x.Id==reviewerId));
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
            Assert.False(await cleanup.Database.CanConnectAsync());
        }
    }

    private sealed class FixtureClock(DateTimeOffset now):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>now;
    }

    private static void AssertAdvisory(RacCompetencyTrainingReview.Report report)
    {
        Assert.False(report.PracticeVerified);
        Assert.False(report.IndependentReviewVerified);
        Assert.False(report.CertificationAuthorized);
        Assert.False(report.CareerAuthorized);
        Assert.False(report.ActivationAuthorized);
        Assert.False(report.TradingAuthorized);
    }
}
