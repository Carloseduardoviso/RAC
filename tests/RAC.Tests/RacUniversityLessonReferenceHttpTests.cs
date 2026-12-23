using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Tests;

public sealed partial class RacBrainLessonReferenceNominationHttpTests
{
    private const string UniversityLesson="/api/admin/university/lesson-reference";
    private const string ProvenanceModule="COLLECTIVE_MEMORY_PROVENANCE";
    private static string LessonTarget(Fixture f,string member="daniel",string module=ProvenanceModule)
        =>UniversityLesson+"?memberId="+member+"&moduleId="+module+"&decisionId="+f.DecisionId.ToString("D")+"&packetDigest="+Packet;

    [Fact]
    public async Task University_reference_needs_current_owner_nomination_and_never_validates_lesson()
    {
        await using var f=await Fixture.CreateAsync();using var owner=await f.LoginAsync(RacRoles.Administrator);
        var target=LessonTarget(f);
        await Call(owner,HttpMethod.Get,target,HttpStatusCode.Conflict);
        var hash=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        // Preview alone is not a nomination and cannot be used by University.
        await Call(owner,HttpMethod.Get,target,HttpStatusCode.Conflict);
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.OK,true);
        var curriculum=await Call(owner,HttpMethod.Get,"/api/admin/university/curriculum?memberId=daniel",HttpStatusCode.OK);
        var view=await Call(owner,HttpMethod.Get,target,HttpStatusCode.OK);
        Assert.Equal(new[]{"activationAuthorized","certificationAuthorized","independentReviewVerified",
            "lessonValidated","memberId","moduleId","planId","practiceVerified","referenceNominationVerified",
            "sharingAuthorized","sourceContentVerified","status","tradingAuthorized"},view.EnumerateObject()
            .Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
        Assert.Equal("REFERENCE_CANDIDATE_REVIEW_REQUIRED",view.GetProperty("status").GetString());
        Assert.Equal("daniel",view.GetProperty("memberId").GetString());
        Assert.Equal(ProvenanceModule,view.GetProperty("moduleId").GetString());
        Assert.Equal(curriculum.GetProperty("planId").GetString(),view.GetProperty("planId").GetString());
        Assert.True(view.GetProperty("referenceNominationVerified").GetBoolean());
        foreach(var flag in new[]{"activationAuthorized","certificationAuthorized","independentReviewVerified",
            "lessonValidated","practiceVerified","sharingAuthorized","sourceContentVerified","tradingAuthorized"})
            Assert.False(view.GetProperty(flag).GetBoolean());
        var serialized=view.GetRawText();
        Assert.DoesNotContain(f.DecisionId.ToString("D"),serialized);
        Assert.DoesNotContain(f.MemoryId.ToString("D"),serialized);
        Assert.DoesNotContain(Packet,serialized);
        Assert.DoesNotContain(hash,serialized);
        Assert.DoesNotContain(f.ReviewerId.ToString("D"),serialized);
        Assert.Equal(1,await f.CountAsync());
        Assert.Equal(serialized,(await Call(owner,HttpMethod.Get,target,HttpStatusCode.OK)).GetRawText());
        await using var db=f.Context();
        Assert.Empty(await db.OrganizationTrainingAssessments.ToListAsync());
        Assert.Empty(await db.CollectiveMemoryReviews.ToListAsync());
        Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task University_reference_owner_and_current_module_scope_are_mandatory()
    {
        await using var f=await Fixture.CreateAsync();using var owner=await f.LoginAsync(RacRoles.Administrator);
        using var anonymous=f.Client();using var risk=await f.LoginAsync(RacRoles.RiskReviewer);
        using var otherOwner=await f.LoginSecondOwnerAsync();
        var target=LessonTarget(f);
        var hash=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.OK,true);
        await Call(anonymous,HttpMethod.Get,target,HttpStatusCode.Unauthorized);
        await Call(risk,HttpMethod.Get,target,HttpStatusCode.Forbidden);
        await Call(otherOwner,HttpMethod.Get,target,HttpStatusCode.Conflict);
        // Even another valid curriculum module is not a purpose for this evidence preflight.
        await Call(owner,HttpMethod.Get,LessonTarget(f,module:"SECURITY_AND_SCOPE"),HttpStatusCode.Forbidden);
        await Call(owner,HttpMethod.Get,LessonTarget(f,member:"not_registered"),HttpStatusCode.Forbidden);
        await Call(owner,HttpMethod.Get,target+"&extra=1",HttpStatusCode.BadRequest);
        await Call(owner,HttpMethod.Get,target.Replace("memberId=daniel","memberId=%64aniel"),HttpStatusCode.BadRequest);
        await Call(owner,HttpMethod.Get,target.Replace(Packet,Packet.ToLowerInvariant()),HttpStatusCode.BadRequest);
        await Call(owner,HttpMethod.Get,target,HttpStatusCode.BadRequest,body:"{}");
        await Call(owner,HttpMethod.Get,target.Replace(Packet,new string('B',64)),HttpStatusCode.Conflict);
        Assert.Equal(1,await f.CountAsync());
    }

    [Fact]
    public async Task University_reference_rechecks_recorded_reviewer_metadata_and_active_session()
    {
        await using var f=await Fixture.CreateAsync();using var owner=await f.LoginAsync(RacRoles.Administrator);
        var hash=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.OK,true);
        await Call(owner,HttpMethod.Get,LessonTarget(f),HttpStatusCode.OK);
        await using(var db=f.Context())
        {
            var reviewer=await db.Users.SingleAsync(x=>x.Id==f.ReviewerId);reviewer.Enabled=false;await db.SaveChangesAsync();
        }
        await Call(owner,HttpMethod.Get,LessonTarget(f),HttpStatusCode.Conflict);
        await using(var db=f.Context())
        {
            var reviewer=await db.Users.SingleAsync(x=>x.Id==f.ReviewerId);reviewer.Enabled=true;
            var source=await db.ResearchKnowledge.SingleAsync(x=>x.Id==f.KnowledgeId);source.Category="RISK";
            await db.SaveChangesAsync();
        }
        await Call(owner,HttpMethod.Get,LessonTarget(f),HttpStatusCode.Conflict);
        await using(var db=f.Context())
            await db.UserSessions.Where(x=>x.UserId==f.OwnerId).ExecuteDeleteAsync();
        await Call(owner,HttpMethod.Get,LessonTarget(f),HttpStatusCode.Unauthorized);
        Assert.Equal(1,await f.CountAsync());
    }

    [Fact]
    public async Task University_reference_missing_nomination_schema_fails_closed()
    {
        await using var f=await Fixture.CreateAsync(false);using var owner=await f.LoginAsync(RacRoles.Administrator);
        await Call(owner,HttpMethod.Get,LessonTarget(f),HttpStatusCode.ServiceUnavailable);
    }
}
