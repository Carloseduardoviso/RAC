using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed partial class RacBrainLessonReferenceNominationHttpTests
{
    private const string Path="/api/admin/brain/lesson-reference-nomination";
    private const string Prior="20261223030000_BrainDepartmentGraphReceipt";
    private static readonly string Packet=new('A',64);
    private const string Sentinel="SYNTHETIC_PRIVATE_CONTENT_DO_NOT_RETURN";
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}=Guid.NewGuid();
        public Guid ReviewerId{get;}=Guid.NewGuid();
        public Guid DecisionId{get;}=Guid.NewGuid();
        public Guid MemoryId{get;}=Guid.NewGuid();
        public long KnowledgeId{get;private set;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app){this.options=options;App=app;}
        public RacDbContext Context()=>new(options);
        public string Preview=>Path+"?decisionId="+DecisionId.ToString("D")+"&packetDigest="+Packet;
        public string Capture(string hash)=>Preview+"&sourceMetadataSha256="+hash;

        public static async Task<Fixture> CreateAsync(bool latest=true)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_BRAIN_NOMINATION_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();app.UseRacSecurity();app.MapRacAuthentication();app.MapRacAgentAuthentication();
            var f=new Fixture(options,app);
            try
            {
                await using var db=f.Context();
                if(latest)await db.Database.MigrateAsync();else await db.GetService<IMigrator>().MigrateAsync(Prior);
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?f.OwnerId:role==RacRoles.RiskReviewer?f.ReviewerId:Guid.NewGuid(),
                        UserName=role,NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,f.password);db.Users.Add(user);
                }
                var now=DateTimeOffset.UtcNow.AddMinutes(-2);
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/nomination-fixture",
                    Title=Sentinel,AuthorsJson="[\""+Sentinel+"\"]",DiscoveredUtc=now});
                var k=new ResearchKnowledgeRecord{Doi="10.1234/nomination-fixture",Category="METHOD",
                    Term=Sentinel,Evidence=Sentinel,EvidenceLevel="TITLE_MENTION",ExtractorVersion="1",ExtractedUtc=now};
                db.ResearchKnowledge.Add(k);await db.SaveChangesAsync();f.KnowledgeId=k.Id;
                db.CollectiveMemory.Add(new RacCollectiveMemoryRecord{Id=f.MemoryId,RegisteredBy="rebeca",
                    KnowledgeId=k.Id,CreatedUtc=now.AddSeconds(1)});await db.SaveChangesAsync();
                // Synthetic stored reference: not authenticated independent review or lesson.
                db.HumanScientificDecisions.Add(new RacHumanScientificDecisionRecord{Id=f.DecisionId,MemoryId=f.MemoryId,
                    EvidenceId="knowledge:"+k.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    PacketDigest=Packet,HumanReviewerId=f.ReviewerId.ToString("D"),
                    Decision="ACCEPT_FOR_FURTHER_REVIEW",Justification=Sentinel,RecordedUtc=now.AddSeconds(2)});
                await db.SaveChangesAsync();await app.StartAsync();return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        public HttpClient Client()=>new(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(App.Urls.Single())};
        public async Task<HttpClient> LoginAsync(string role)
        {
            var client=Client();using var login=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login");
            login.Headers.Add(RacAuthentication.CsrfHeader,"1");
            login.Content=JsonContent.Create(new{UserName=role,Password=password});
            using var response=await client.SendAsync(login);Assert.Equal(HttpStatusCode.OK,response.StatusCode);return client;
        }
        public async Task<HttpClient> LoginSecondOwnerAsync()
        {
            const string name="second-owner";
            await using(var db=Context())
            {
                var user=new RacUser{Id=Guid.NewGuid(),UserName=name,NormalizedUserName=name.ToUpperInvariant(),
                    Role=RacRoles.Administrator,PasswordHash=""};
                user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,password);
                db.Users.Add(user);await db.SaveChangesAsync();
            }
            return await LoginAsync(name);
        }

        public async Task<int> CountAsync()
        {
            await using var db=Context();
            return await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM rac.BrainLessonReferenceNominations").SingleAsync();
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=Context();await db.Database.EnsureDeletedAsync();}
        }
    }

    private static async Task<JsonElement> Call(HttpClient client,HttpMethod method,string target,
        HttpStatusCode status,bool csrf=false,string? body=null)
    {
        using var req=new HttpRequestMessage(method,new Uri(client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target,
            new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        if(csrf)req.Headers.Add(RacAuthentication.CsrfHeader,"1");
        if(body is not null)req.Content=new StringContent(body,Encoding.UTF8,"application/json");
        using var res=await client.SendAsync(req);Assert.Equal(status,res.StatusCode);Assert.True(res.Headers.CacheControl?.NoStore);
        var text=await res.Content.ReadAsStringAsync();Assert.DoesNotContain(Sentinel,text);Assert.DoesNotContain("10.1234/nomination-fixture",text);
        if(status!=HttpStatusCode.OK){Assert.True(string.IsNullOrWhiteSpace(text));return default;}
        using var json=JsonDocument.Parse(text);return json.RootElement.Clone();
    }
    private static string AssertView(JsonElement view,string state,bool changed)
    {
        Assert.Equal(new[]{"executionAuthorized","lessonValidated","nominatedUtc","nominationChanged",
            "sharingAuthorized","sourceContentVerified","sourceMetadataSha256","status","tradingAuthorized"},
            view.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
        Assert.Equal(state,view.GetProperty("status").GetString());Assert.Equal(changed,view.GetProperty("nominationChanged").GetBoolean());
        foreach(var flag in new[]{"executionAuthorized","lessonValidated","sharingAuthorized","sourceContentVerified","tradingAuthorized"})
            Assert.False(view.GetProperty(flag).GetBoolean());
        var hash=view.GetProperty("sourceMetadataSha256").GetString()!;Assert.Matches("^[A-F0-9]{64}$",hash);return hash;
    }

    [Fact]
    public async Task Owner_preview_is_read_only_capture_is_append_only_exact_replay_does_not_share_lesson()
    {
        await using var f=await Fixture.CreateAsync();using var owner=await f.LoginAsync(RacRoles.Administrator);
        var preview=await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK);
        var hash=AssertView(preview,"REFERENCE_REVIEW_CANDIDATE",false);
        Assert.Equal(JsonValueKind.Null,preview.GetProperty("nominatedUtc").ValueKind);Assert.Equal(0,await f.CountAsync());
        var capture=await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.OK,true);
        Assert.Equal(hash,AssertView(capture,"OWNER_NOMINATED_REFERENCE_ONLY",true));
        var original=capture.GetProperty("nominatedUtc").GetString();
        var replay=await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.OK,true);
        Assert.Equal(hash,AssertView(replay,"OWNER_NOMINATED_REFERENCE_ONLY",false));
        Assert.Equal(original,replay.GetProperty("nominatedUtc").GetString());Assert.Equal(1,await f.CountAsync());
        Assert.Equal(hash,AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"OWNER_NOMINATED_REFERENCE_ONLY",false));
        await using var db=f.Context();Assert.Empty(await db.CollectiveMemoryReviews.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
        await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync("DELETE FROM rac.BrainLessonReferenceNominations"));
        await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync("UPDATE rac.BrainLessonReferenceNominations SET PacketDigest=PacketDigest"));
        await Assert.ThrowsAsync<SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(Prior));
        Assert.Equal(1,await f.CountAsync());
    }

    [Fact]
    public async Task Auth_csrf_strict_grammar_unknown_decision_and_wrong_packet_fail_closed()
    {
        await using var f=await Fixture.CreateAsync();using var anonymous=f.Client();using var risk=await f.LoginAsync(RacRoles.RiskReviewer);
        using var owner=await f.LoginAsync(RacRoles.Administrator);
        await Call(anonymous,HttpMethod.Get,f.Preview,HttpStatusCode.Unauthorized);await Call(risk,HttpMethod.Get,f.Preview,HttpStatusCode.Forbidden);
        var hash=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.Forbidden);
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.BadRequest,true,"{}");
        await Call(owner,HttpMethod.Get,f.Preview+"&extra=1",HttpStatusCode.BadRequest);
        await Call(owner,HttpMethod.Get,f.Preview.Replace(Packet,Packet.ToLowerInvariant()),HttpStatusCode.BadRequest);
        await Call(owner,HttpMethod.Get,f.Preview.Replace(Packet,new string('B',64)),HttpStatusCode.Conflict);
        await Call(owner,HttpMethod.Get,f.Preview.Replace(f.DecisionId.ToString("D"),Guid.NewGuid().ToString("D")),HttpStatusCode.Conflict);
        Assert.Equal(0,await f.CountAsync());
    }

    [Fact]
    public async Task Metadata_drift_rejects_old_preview_and_later_receipt_cannot_be_replaced()
    {
        await using var f=await Fixture.CreateAsync();using var owner=await f.LoginAsync(RacRoles.Administrator);
        var hash=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        await using(var db=f.Context()){var k=await db.ResearchKnowledge.SingleAsync(x=>x.Id==f.KnowledgeId);k.Category="RISK";await db.SaveChangesAsync();}
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.Conflict,true);Assert.Equal(0,await f.CountAsync());
        var next=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        Assert.NotEqual(hash,next);await Call(owner,HttpMethod.Post,f.Capture(next),HttpStatusCode.OK,true);
        await using(var db=f.Context()){var k=await db.ResearchKnowledge.SingleAsync(x=>x.Id==f.KnowledgeId);k.Category="METHOD";await db.SaveChangesAsync();}
        await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.Conflict);
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.Conflict,true);Assert.Equal(1,await f.CountAsync());
    }

    [Fact]
    public async Task Negative_decision_or_disabled_reviewer_blocks_nomination()
    {
        await using var f=await Fixture.CreateAsync();using var owner=await f.LoginAsync(RacRoles.Administrator);
        var hash=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        await using(var db=f.Context()){var reviewer=await db.Users.SingleAsync(x=>x.Id==f.ReviewerId);reviewer.Enabled=false;await db.SaveChangesAsync();}
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.Conflict,true);
        await using(var db=f.Context())
        {
            var reviewer=await db.Users.SingleAsync(x=>x.Id==f.ReviewerId);reviewer.Enabled=true;
            db.HumanScientificDecisions.Add(new RacHumanScientificDecisionRecord{Id=Guid.NewGuid(),MemoryId=f.MemoryId,
                EvidenceId="knowledge:"+f.KnowledgeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                PacketDigest=new string('B',64),HumanReviewerId=f.OwnerId.ToString("D"),
                Decision="REJECT",Justification=Sentinel,RecordedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.Conflict);await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.Conflict,true);
        Assert.Equal(0,await f.CountAsync());
    }

    [Fact]
    public async Task Concurrent_exact_capture_has_one_record_and_revoked_owner_cannot_replay()
    {
        await using var f=await Fixture.CreateAsync();using var first=await f.LoginAsync(RacRoles.Administrator);using var second=await f.LoginAsync(RacRoles.Administrator);
        var hash=AssertView(await Call(first,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        var replies=await Task.WhenAll(Call(first,HttpMethod.Post,f.Capture(hash),HttpStatusCode.OK,true),Call(second,HttpMethod.Post,f.Capture(hash),HttpStatusCode.OK,true));
        Assert.Single(replies,x=>x.GetProperty("nominationChanged").GetBoolean());Assert.Equal(1,await f.CountAsync());
        await using(var db=f.Context()){await db.UserSessions.Where(x=>x.UserId==f.OwnerId).ExecuteDeleteAsync();}
        await Call(first,HttpMethod.Get,f.Preview,HttpStatusCode.Unauthorized);Assert.Equal(1,await f.CountAsync());
    }

    [Fact]
    public async Task Missing_nomination_schema_fails_closed()
    {
        await using var f=await Fixture.CreateAsync(false);using var owner=await f.LoginAsync(RacRoles.Administrator);
        await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.ServiceUnavailable);
    }
    [Fact]
    public async Task Capacity_is_bounded_without_eviction_or_partial_capture()
    {
        await using var f=await Fixture.CreateAsync();using var owner=await f.LoginAsync(RacRoles.Administrator);
        var hash=AssertView(await Call(owner,HttpMethod.Get,f.Preview,HttpStatusCode.OK),"REFERENCE_REVIEW_CANDIDATE",false);
        await using(var db=f.Context())
        {
            var now=DateTimeOffset.UtcNow.AddMinutes(-1);
            var knowledge=Enumerable.Range(0,500).Select(i=>new ResearchKnowledgeRecord{
                Doi="10.1234/nomination-fixture",Category="METHOD",Term="synthetic-cap-"+i,
                Evidence="synthetic",EvidenceLevel="TITLE_MENTION",ExtractorVersion="1",ExtractedUtc=now}).ToArray();
            db.ResearchKnowledge.AddRange(knowledge);await db.SaveChangesAsync();
            var memories=knowledge.Select(k=>new RacCollectiveMemoryRecord{Id=Guid.NewGuid(),RegisteredBy="rebeca",
                KnowledgeId=k.Id,CreatedUtc=now}).ToArray();
            db.CollectiveMemory.AddRange(memories);await db.SaveChangesAsync();
            var decisions=memories.Select(m=>new RacHumanScientificDecisionRecord{Id=Guid.NewGuid(),MemoryId=m.Id,
                EvidenceId="knowledge:"+m.KnowledgeId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                PacketDigest=new string('C',64),HumanReviewerId=f.ReviewerId.ToString("D"),
                Decision="ACCEPT_FOR_FURTHER_REVIEW",Justification="synthetic capacity",RecordedUtc=now}).ToArray();
            db.HumanScientificDecisions.AddRange(decisions);await db.SaveChangesAsync();
            var packet=new string('C',64);var fakeMetadata=new string('D',64);
            // Explicit synthetic fixtures, not consumer-created nominations.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO rac.BrainLessonReferenceNominations
                    (DecisionId,MemoryId,OwnerId,PacketDigest,SourceMetadataSha256,NominatedUtc)
                SELECT Id,MemoryId,{f.OwnerId},PacketDigest,{fakeMetadata},{now}
                FROM rac.HumanScientificDecisions WHERE PacketDigest={packet}
                """);
        }
        Assert.Equal(500,await f.CountAsync());
        await Call(owner,HttpMethod.Post,f.Capture(hash),HttpStatusCode.ServiceUnavailable,true);
        Assert.Equal(500,await f.CountAsync());
    }
}
