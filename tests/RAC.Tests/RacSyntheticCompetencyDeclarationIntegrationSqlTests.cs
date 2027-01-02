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
    public Task RecoveredDeclarationAndExplicitFictionalReviewRemainAdvisory() => Exercise(null);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task RecoveredDistinctDeclarationVersionsPreserveHistoricalAdvisory(bool olderPassed)
        => Exercise(olderPassed);

    private static async Task Exercise(bool? olderPassed)
    {
        if(!OperatingSystem.IsWindows())return;
        var database="RAC_COMPETENCY_DECLARE_FIXTURE_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+database+";Integrated Security=True;TrustServerCertificate=True;Pooling=False").Options;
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
            // The historical declaration is recorded independently, never derived
            // from a later assessment or invented by an evaluator.
            RacOrganizationTrainingAssessmentStore.Receipt? previousReceipt=null;
            RacOrganizationTrainingPolicy.Observation[] previous=[];
            if(olderPassed.HasValue)
            {
                previous=[new(declared[0].ModuleId,Digest("fictional-older-declaration"),
                    olderPassed.Value,now.AddDays(-4),plan.PlanId)];
                var olderStore=new RacOrganizationTrainingAssessmentStore(factory,new FixtureClock(now.AddDays(-3)));
                previousReceipt=await olderStore.RecordAsync(principal,memberId,previous,default);
                Assert.True(previousReceipt.Created);
                Assert.Equal("DECLARED_UNVERIFIED",previousReceipt.VerificationStatus);
                Assert.False(previousReceipt.ActivationAuthorized);
                Assert.False(previousReceipt.TradingAuthorized);
            }
            var receipt=await store.RecordAsync(principal,memberId,declared,default);
            Assert.Equal("INDEPENDENT_REVIEW_REQUIRED",receipt.AssessmentStatus);
            Assert.Equal("DECLARED_UNVERIFIED",receipt.VerificationStatus);
            Assert.False(receipt.ActivationAuthorized);
            Assert.False(receipt.TradingAuthorized);

            await using var db=factory.CreateDbContext();
            var rows=await db.OrganizationTrainingAssessments.AsNoTracking()
                .OrderBy(x=>x.AssessmentSha256).ToArrayAsync();
            Assert.Equal(olderPassed.HasValue?2:1,rows.Length);
            var row=Assert.Single(rows,x=>x.AssessmentSha256==receipt.AssessmentSha256);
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
                return RacDeclaredCompetencyReview.Evaluate(plan,policy,roster,recovered,criteria,details,explicitReviews,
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

            if(olderPassed.HasValue)
            {
                var previousSha=previousReceipt!.AssessmentSha256;
                Assert.NotEqual(receipt.AssessmentSha256,previousSha);
                var olderRow=Assert.Single(rows,x=>x.AssessmentSha256==previousSha);
                Assert.True(olderRow.RecordedUtc<row.RecordedUtc);
                var olderIntegrity=RacOrganizationTrainingDeclarationIntegrity.Inspect(plan,olderRow,now);
                Assert.True(olderIntegrity.DeclarationIntegrityVerified);
                Assert.False(olderIntegrity.OriginVerified);
                Assert.False(olderIntegrity.TrainingVerified);
                Assert.False(olderIntegrity.ActivationAuthorized);
                Assert.False(olderIntegrity.TradingAuthorized);
                using var olderJson=JsonDocument.Parse(olderRow.EvidenceJson);
                var olderRecovered=olderJson.RootElement.GetProperty("Observations")
                    .Deserialize<RacOrganizationTrainingPolicy.Observation[]>()!;
                Assert.Equal(previous,olderRecovered);
                var history=olderRecovered.Concat(recovered).ToArray();

                var historyReview=RacDeclaredCompetencyReview.EvaluateWithHistory(plan,policy,roster,
                    recovered,history,criteria,practical,reviews,nominations,TimeSpan.FromDays(30),now);
                Assert.Equal("DECLARED_COMPETENCY_REVIEW_READY",historyReview.CurrentReviewStatus);
                Assert.Equal(olderPassed.Value?"DECLARED_HISTORY_COMPETENCY_REVIEW_READY":
                    "REVIEW_AND_RETRAINING_RECOMMENDED",historyReview.Status);
                var module=Assert.Single(historyReview.HistoricalReview.Modules,
                    x=>x.ModuleId==olderRecovered[0].ModuleId);
                Assert.Equal(olderPassed.Value?2:1,module.RecentPassedCount);
                Assert.Equal(olderPassed.Value?0:1,module.RecentFailedCount);
                Assert.Equal(0,module.ReusedDigestObservationCount);
                Assert.False(historyReview.HistoryVerified);
                Assert.False(historyReview.PracticeVerified);
                Assert.False(historyReview.IndependentReviewVerified);
                Assert.False(historyReview.CertificationAuthorized);
                Assert.False(historyReview.CareerAuthorized);
                Assert.False(historyReview.ActivationAuthorized);
                Assert.False(historyReview.TradingAuthorized);

                // Omitting current history must not silently replace the
                // explicitly recovered current declaration.
                Assert.Throws<ArgumentException>(()=>RacDeclaredCompetencyReview.EvaluateWithHistory(plan,
                    policy,roster,recovered,olderRecovered,criteria,practical,reviews,nominations,
                    TimeSpan.FromDays(30),now));
            }

            var after=await db.OrganizationTrainingAssessments.AsNoTracking()
                .OrderBy(x=>x.AssessmentSha256).ToArrayAsync();
            Assert.Equal(rows.Select(x=>(x.AssessmentSha256,x.EvidenceJson,x.RecordedUtc)),
                after.Select(x=>(x.AssessmentSha256,x.EvidenceJson,x.RecordedUtc)));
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
