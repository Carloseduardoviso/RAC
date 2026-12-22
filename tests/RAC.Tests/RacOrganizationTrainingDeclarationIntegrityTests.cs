using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingDeclarationIntegrityTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly Guid Actor=Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly RacOrganizationTrainingPolicy.Plan Plan=RacOrganizationTrainingPolicy.Create("fixture-audit","AUDIT");
    private static RacOrganizationTrainingPolicy.Observation Observation()
        =>new(Plan.RequiredModules[0],new string('a',64),false,Now.AddMinutes(-1),Plan.PlanId);
    private static string Hash(string json)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    private static RacOrganizationTrainingAssessmentRecord Legacy()
    {
        var observation=Observation();
        var assessment=RacOrganizationTrainingPolicy.Assess(Plan,[observation],Now);
        var canonical=observation with {EvidenceSha256=observation.EvidenceSha256.ToUpperInvariant(),
            ObservedUtc=observation.ObservedUtc.ToUniversalTime()};
        var json=JsonSerializer.Serialize(new{Schema="RAC_TRAINING_DECLARATION_V1",MemberId=Plan.MemberId,
            Role=Plan.Role,Plan.PlanId,SubmittedById=Actor,Observations=new[]{canonical},assessment.Status,
            assessment.PassedModules,assessment.MissingModules});
        return new(){AssessmentSha256=Hash(json),MemberId=Plan.MemberId,PlanId=Plan.PlanId,SubmittedById=Actor,
            AssessmentStatus=assessment.Status,VerificationStatus="DECLARED_UNVERIFIED",EvidenceJson=json,RecordedUtc=Now};
    }

    [Fact]
    public void LegacyCanonicalBytesRemainCompatibleAndIntegrityNeverMeansTrainingProof()
    {
        var legacy=Legacy();
        var created=RacOrganizationTrainingDeclarationIntegrity.Create(Plan,Actor,[Observation()],Now);
        Assert.Equal(legacy.EvidenceJson,created.EvidenceJson);
        Assert.Equal(legacy.AssessmentSha256,created.AssessmentSha256);
        var result=RacOrganizationTrainingDeclarationIntegrity.Inspect(Plan,legacy,Now.AddMinutes(1));
        Assert.True(result.DeclarationIntegrityVerified);
        Assert.Equal("RETRAINING_REQUIRED",result.AssessmentStatus);
        Assert.False(result.OriginVerified);Assert.False(result.TrainingVerified);
        Assert.False(result.ActivationAuthorized);Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void RejectsRehashedForgeryAndNonCanonicalJsonWithoutExposingBody()
    {
        var legacy=Legacy();
        legacy.EvidenceJson=legacy.EvidenceJson.Replace("RETRAINING_REQUIRED","INDEPENDENT_REVIEW_REQUIRED");
        legacy.AssessmentSha256=Hash(legacy.EvidenceJson);
        legacy.AssessmentStatus="INDEPENDENT_REVIEW_REQUIRED";
        var bad=RacOrganizationTrainingDeclarationIntegrity.Inspect(Plan,legacy,Now);
        Assert.False(bad.DeclarationIntegrityVerified);
        Assert.Equal("INVALID_DECLARATION",bad.AssessmentStatus);
        Assert.DoesNotContain("INDEPENDENT_REVIEW_REQUIRED",JsonSerializer.Serialize(bad));
        legacy=Legacy();
        legacy.EvidenceJson=" "+legacy.EvidenceJson;
        legacy.AssessmentSha256=Hash(legacy.EvidenceJson);
        Assert.False(RacOrganizationTrainingDeclarationIntegrity.Inspect(Plan,legacy,Now).DeclarationIntegrityVerified);
    }

    [Fact]
    public void RejectsMismatchedIdentityActorPlanStatusOrChronology()
    {
        var cases=new Action<RacOrganizationTrainingAssessmentRecord>[] {
            x=>x.MemberId="FIXTURE-AUDIT",x=>x.PlanId=new string('B',64),x=>x.SubmittedById=Guid.NewGuid(),
            x=>x.AssessmentStatus="INDEPENDENT_REVIEW_REQUIRED",x=>x.VerificationStatus="VERIFIED",
            x=>x.RecordedUtc=Now.AddMinutes(1),x=>x.RecordedUtc=Now.AddMinutes(-2),x=>x.AssessmentSha256=new string('D',64),
            x=>x.EvidenceJson="{\"invalid\":true}",x=>x.EvidenceJson=new string(' ',33000)
        };
        foreach(var alter in cases)
        {
            var row=Legacy();alter(row);
            var result=RacOrganizationTrainingDeclarationIntegrity.Inspect(Plan,row,Now);
            Assert.False(result.DeclarationIntegrityVerified);
            Assert.Equal("INVALID_DECLARATION",result.AssessmentStatus);
        }
    }

    [Fact]
    public void StructurallyValidPositiveDeclarationStillDoesNotAuthenticateOriginOrActivate()
    {
        var observations=Plan.RequiredModules.Select((m,i)=>new RacOrganizationTrainingPolicy.Observation(m,
            (i+1).ToString("X64"),true,Now.AddMinutes(-1),Plan.PlanId)).ToArray();
        var created=RacOrganizationTrainingDeclarationIntegrity.Create(Plan,Actor,observations,Now);
        var row=new RacOrganizationTrainingAssessmentRecord{AssessmentSha256=created.AssessmentSha256,
            MemberId=Plan.MemberId,PlanId=Plan.PlanId,SubmittedById=Actor,
            AssessmentStatus="INDEPENDENT_REVIEW_REQUIRED",VerificationStatus="DECLARED_UNVERIFIED",
            EvidenceJson=created.EvidenceJson,RecordedUtc=Now};
        var result=RacOrganizationTrainingDeclarationIntegrity.Inspect(Plan,row,Now);
        Assert.True(result.DeclarationIntegrityVerified);
        Assert.Equal("INDEPENDENT_REVIEW_REQUIRED",result.AssessmentStatus);
        Assert.False(result.OriginVerified);Assert.False(result.TrainingVerified);
        Assert.False(result.ActivationAuthorized);Assert.False(result.TradingAuthorized);
    }
}
