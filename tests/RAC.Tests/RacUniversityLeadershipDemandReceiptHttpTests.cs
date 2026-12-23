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

public sealed class RacUniversityLeadershipDemandReceiptHttpTests
{
    private const string Path="/api/admin/university/leadership-demand-receipts";
    private const string Body="{\"maxDirectReports\":100,\"maxOutstandingTasks\":100,\"captureAcknowledged\":true}";
    private const string Earlier="20261222132256_RacUserSessions";
    private sealed class Fixture:IAsyncDisposable
    {
        readonly DbContextOptions<RacDbContext> options;
        readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,Guid owner)
        {this.options=options;App=app;OwnerId=owner;}
        public RacDbContext Context()=>new(options);
        public static async Task<Fixture> CreateAsync(bool latest=true)
        {
            var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_LEADERSHIP_RECEIPT_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15}.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();app.UseRacSecurity();app.MapRacAuthentication();app.MapRacAgentAuthentication();
            var fixture=new Fixture(options,app,Guid.NewGuid());
            try
            {
                await using var db=new RacDbContext(options);
                if(latest)await db.Database.MigrateAsync();else await db.GetService<IMigrator>().MigrateAsync(Earlier);
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?fixture.OwnerId:Guid.NewGuid(),UserName=role,
                        NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,fixture.password);db.Users.Add(user);
                }
                await db.SaveChangesAsync();await app.StartAsync();return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public HttpClient Client()=>new(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(App.Urls.Single())};
        public async Task<HttpClient> LoginAsync(string role)
        {
            var client=Client();using var request=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login");
            request.Headers.Add(RacAuthentication.CsrfHeader,"1");request.Content=JsonContent.Create(new{UserName=role,Password=password});
            using var response=await client.SendAsync(request);Assert.Equal(HttpStatusCode.OK,response.StatusCode);return client;
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();}
        }
    }

    private static async Task<JsonElement> Call(HttpClient client,HttpStatusCode status,string target=Path,string? body=Body,string[]? csrf=null,
        string mediaType="application/json",bool includeCsrf=true)
    {
        var absolute=client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target;
        using var request=new HttpRequestMessage(HttpMethod.Post,new Uri(absolute,new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        if(includeCsrf)request.Headers.TryAddWithoutValidation(RacAuthentication.CsrfHeader,csrf??["1"]);
        if(body is not null)request.Content=new StringContent(body,Encoding.UTF8,mediaType);
        using var response=await client.SendAsync(request);Assert.Equal(status,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);var text=await response.Content.ReadAsStringAsync();
        if(status!=HttpStatusCode.OK){Assert.True(string.IsNullOrWhiteSpace(text));return default;}
        using var doc=JsonDocument.Parse(text);return doc.RootElement.Clone();
    }
    private static string Check(JsonElement result,bool created,long tasks)
    {
        var keys=new[]{"activationAuthorized","availabilityVerified","certificationAuthorized","created","evidenceSha256",
            "leaderCount","maxDirectReports","maxOutstandingTasks","outstandingTaskCount","overloadedLeaderCount",
            "registrationAuthorized","status","tradingAuthorized","trainingAuthorized"};
        Assert.Equal(keys,result.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal("DECLARED_THRESHOLDS_METADATA_ONLY",result.GetProperty("status").GetString());
        Assert.Equal(created,result.GetProperty("created").GetBoolean());Assert.Equal(100,result.GetProperty("maxDirectReports").GetInt32());
        Assert.Equal(100,result.GetProperty("maxOutstandingTasks").GetInt32());Assert.Equal(3,result.GetProperty("leaderCount").GetInt32());
        Assert.Equal(tasks,result.GetProperty("outstandingTaskCount").GetInt64());Assert.Equal(0,result.GetProperty("overloadedLeaderCount").GetInt32());
        foreach(var flag in new[]{"activationAuthorized","availabilityVerified","certificationAuthorized","registrationAuthorized","tradingAuthorized","trainingAuthorized"})
            Assert.False(result.GetProperty(flag).GetBoolean());
        foreach(var forbidden in new[]{"daniel","rebeca","carlos","PRIVATE_FIXTURE_DESCRIPTION","Members","Reservations","actor","MemberId","EvidenceJson","sessionId","PasswordHash"})
            Assert.DoesNotContain(forbidden,result.GetRawText(),StringComparison.OrdinalIgnoreCase);
        var hash=result.GetProperty("evidenceSha256").GetString()!;Assert.Matches("^[0-9A-F]{64}$",hash);return hash;
    }
    private static RacAgentTaskRecord TaskRow(string specialist="daniel",string leader="rebeca",string state="Pending")
        =>new(){Id=Guid.NewGuid(),Specialist=specialist,Leader=leader,Status=state,Description="PRIVATE_FIXTURE_DESCRIPTION",UpdatedUtc=DateTimeOffset.UtcNow};
    private static async Task AssertNoOtherWrites(Fixture fixture,int tasks,int receipts)
    {
        await using var db=fixture.Context();Assert.Equal(tasks,await db.AgentTasks.CountAsync());
        Assert.Equal(receipts,await db.OrganizationLeadershipDemandEvidence.CountAsync());Assert.Equal(21,await db.OrganizationMembers.CountAsync());
        Assert.Empty(await db.OrganizationLeadershipProposalEvidence.ToListAsync());Assert.Empty(await db.OrganizationDemandEvaluations.ToListAsync());
        Assert.Empty(await db.OrganizationComputeReservations.ToListAsync());Assert.Empty(await db.AgentCredentials.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }
    [Fact]
    public async Task Explicit_capture_is_content_addressed_idempotent_and_changes_only_archive()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using(var get=await owner.GetAsync(Path))Assert.Contains(get.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed,HttpStatusCode.Forbidden});
        await AssertNoOtherWrites(fixture,0,0);
        var factory=fixture.App.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();var reader=new RacOrganizationLeadershipDemandReader(factory);
        var initial=await reader.ReadAsync(100,100,default);
        var first=Check(await Call(owner,HttpStatusCode.OK),true,0);Assert.Equal(initial.EvidenceSha256,first);
        Assert.Equal(first,Check(await Call(owner,HttpStatusCode.OK),false,0));
        await using(var db=fixture.Context())
        {db.AgentTasks.AddRange(TaskRow(),TaskRow(state:"Completed"));await db.SaveChangesAsync();}
        var changed=await reader.ReadAsync(100,100,default);
        var next=Check(await Call(owner,HttpStatusCode.OK),true,1);Assert.Equal(changed.EvidenceSha256,next);Assert.NotEqual(first,next);
        await using(var db=fixture.Context())
        {
            var rows=await db.OrganizationLeadershipDemandEvidence.AsNoTracking().ToListAsync();Assert.Equal(2,rows.Count);
            foreach(var row in rows)
            {
                Assert.Equal(row.EvidenceSha256,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(row.EvidenceJson))));
                Assert.DoesNotContain("PRIVATE_FIXTURE_DESCRIPTION",row.EvidenceJson);Assert.DoesNotContain("Name",row.EvidenceJson);
            }
        }
        await AssertNoOtherWrites(fixture,2,2);
    }
    [Fact]
    public async Task Owner_csrf_body_and_literal_post_required_no_side_effects()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anon=fixture.Client())await Call(anon,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Call(op,HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Call(risk,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Call(owner,HttpStatusCode.Forbidden,includeCsrf:false);await Call(owner,HttpStatusCode.Forbidden,csrf:["1","1"]);
        foreach(var target in new[]{Path+"?x=1",Path+"/",Path.Replace("/api","/API"),Path.Replace("leadership","%6ceadership")})
            await Call(owner,HttpStatusCode.BadRequest,target:target);
        foreach(var body in new string?[]{null,"{}","[]","null",Body.Replace("true","false"),Body.Replace("true","\"true\""),
            Body.Replace("100","0"),Body.Replace("100","1001"),Body.Replace("100","1.5"),Body.Replace("100","1e2"),
            Body.Replace("\"maxDirectReports\"","\"MaxDirectReports\""),Body.Replace("\"maxOutstandingTasks\":100","\"maxDirectReports\":100"),
            Body.Replace("true","true,\"captureAcknowledged\":true"),Body.Replace("true","true,\"memberId\":\"private\""),Body+new string(' ',513)})
            await Call(owner,HttpStatusCode.BadRequest,body:body);
        await Call(owner,HttpStatusCode.BadRequest,mediaType:"text/plain");await AssertNoOtherWrites(fixture,0,0);
    }
    [Fact]
    public async Task Concurrent_same_capture_creates_one_receipt()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var results=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Call(owner,HttpStatusCode.OK)));
        Assert.Single(results,r=>r.GetProperty("created").GetBoolean());
        Assert.Single(results.Select(r=>Check(r,r.GetProperty("created").GetBoolean(),0)).Distinct());
        await AssertNoOtherWrites(fixture,0,1);
    }
    [Theory]
    [InlineData("Daniel","rebeca","Pending")]
    [InlineData("daniel ","rebeca","Pending")]
    [InlineData("daniel","carlos","Pending")]
    [InlineData("daniel","rebeca","pending")]
    public async Task Invalid_route_never_archives_partial_evidence(string specialist,string leader,string state)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {db.AgentTasks.AddRange(TaskRow(),TaskRow(specialist,leader,state));await db.SaveChangesAsync();}
        await Call(owner,HttpStatusCode.ServiceUnavailable);await AssertNoOtherWrites(fixture,2,0);
    }
    [Fact]
    public async Task Outstanding_rows_and_archive_capacity_fail_closed_without_truncation()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            await db.Database.ExecuteSqlRawAsync("INSERT INTO rac.AgentTasks (Id,Leader,Specialist,Description,Status,Attempts,UpdatedUtc) SELECT TOP (501) NEWID(),'rebeca','daniel','fixture','Pending',0,SYSUTCDATETIME() FROM sys.all_objects a CROSS JOIN sys.all_objects b");
            Assert.Equal(501,await db.AgentTasks.CountAsync());
        }
        await Call(owner,HttpStatusCode.ServiceUnavailable);await AssertNoOtherWrites(fixture,501,0);
        await using(var db=fixture.Context())
        {
            await db.AgentTasks.ExecuteDeleteAsync();
            db.OrganizationLeadershipDemandEvidence.AddRange(Enumerable.Range(1,500).Select(i=>new RacOrganizationLeadershipDemandEvidence{EvidenceSha256=i.ToString("X64"),EvidenceJson="{}",RecordedUtc=DateTimeOffset.UtcNow.AddMinutes(-1)}));
            await db.SaveChangesAsync();
        }
        await Call(owner,HttpStatusCode.ServiceUnavailable);await AssertNoOtherWrites(fixture,0,500);
    }
    [Fact]
    public async Task Old_schema_and_revoked_session_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync(latest:false);using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Call(owner,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.Database.MigrateAsync();
        await Call(owner,HttpStatusCode.OK);
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Call(owner,HttpStatusCode.Unauthorized);await AssertNoOtherWrites(fixture,0,1);
    }
    [Fact]
    public async Task Existing_digest_conflict_oversize_and_future_are_not_reused()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var reader=new RacOrganizationLeadershipDemandReader(fixture.App.Services.GetRequiredService<IDbContextFactory<RacDbContext>>());
        var first=await reader.ReadAsync(100,100,default);
        await using(var db=fixture.Context())
        {
            db.OrganizationLeadershipDemandEvidence.Add(new(){EvidenceSha256=first.EvidenceSha256,EvidenceJson=new string('X',262145),RecordedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        await Call(owner,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())
        {db.AgentTasks.Add(TaskRow());await db.SaveChangesAsync();}
        var second=await reader.ReadAsync(100,100,default);
        await using(var db=fixture.Context())
        {
            db.OrganizationLeadershipDemandEvidence.Add(new(){EvidenceSha256=second.EvidenceSha256,EvidenceJson="{}",RecordedUtc=DateTimeOffset.UtcNow.AddDays(1)});
            await db.SaveChangesAsync();
        }
        await Call(owner,HttpStatusCode.ServiceUnavailable);await AssertNoOtherWrites(fixture,1,2);
    }
}
