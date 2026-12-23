using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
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

public sealed class RacBrainDepartmentGraphHttpTests
{
    private const string Path="/api/admin/brain/department-graph";
    private const string Registry="20261222182415_OrganizationDepartmentRegistry";
    private const string Earlier="20261222181839_OrganizationLeadershipDemandEvidence";
    private const string Request=Path+"?departmentId=research-a&limit=20";

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,Guid ownerId)
        {this.options=options;App=app;OwnerId=ownerId;}
        public RacDbContext Context()=>new(options);

        public static async Task<Fixture> CreateAsync(bool registry=true)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_BRAIN_HTTP_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();
            app.UseRacSecurity();app.MapRacAuthentication();app.MapRacAgentAuthentication();
            var owner=Guid.NewGuid();
            var fixture=new Fixture(options,app,owner);
            try
            {
                await using var db=new RacDbContext(options);
                await db.GetService<IMigrator>().MigrateAsync(registry?Registry:Earlier);
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?owner:Guid.NewGuid(),
                        UserName=role,NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,fixture.password);
                    db.Users.Add(user);
                }
                await db.SaveChangesAsync();
                await app.StartAsync();return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public HttpClient Client()
        {
            var client=new HttpClient(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false})
                {BaseAddress=new Uri(App.Urls.Single())};
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            return client;
        }
        public async Task<HttpClient> LoginAsync(string role)
        {
            var client=Client();
            using var login=await client.PostAsJsonAsync("/api/auth/login",new{UserName=role,Password=password});
            Assert.Equal(HttpStatusCode.OK,login.StatusCode);
            return client;
        }
        public async Task SeedAsync(bool twoMembers=false)
        {
            using var scope=App.Services.CreateScope();
            var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
            var store=new RacOrganizationDepartmentStore(factory);
            await store.CreateAsync("research-a","synthetic-private-label",["MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"],default);
            await store.AssignAsync("daniel","research-a",null,default);
            await store.CreateAsync("research-b","other-synthetic-label",["QUANTITATIVE_RESEARCH"],default);
            await store.AssignAsync("gabriel",twoMembers?"research-a":"research-b",null,default);
            await store.CreateAsync("inactive","synthetic inactive",["MARKET_DISCOVERY"],default);
            await store.DeactivateAsync("inactive",default);
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally
            {
                await App.DisposeAsync();
                await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();
            }
        }
    }

    private static async Task Expect(HttpClient client,string target,HttpStatusCode status)
    {
        // Preserve the exact raw target when testing noncanonical aliases.
        var absolute=client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target;
        using var response=await client.GetAsync(new Uri(absolute,new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        Assert.Equal(status,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if(status!=HttpStatusCode.OK)Assert.True(string.IsNullOrWhiteSpace(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Anonymous_operator_risk_denied_and_only_owner_sees_allowlisted_metadata()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using(var anonymous=fixture.Client())await Expect(anonymous,Request,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Request,HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Request,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using var reply=await owner.GetAsync(Request);
        Assert.Equal(HttpStatusCode.OK,reply.StatusCode);Assert.True(reply.Headers.CacheControl?.NoStore);
        var json=await reply.Content.ReadAsStringAsync();
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Assert.Equal(new[]{"authorizationVerified","executionAuthorized","nodes","originContentVerified","relations","scope","snapshotSha256","status","tradingAuthorized"},
            root.EnumerateObject().Select(p=>p.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.False(root.GetProperty("authorizationVerified").GetBoolean());Assert.False(root.GetProperty("originContentVerified").GetBoolean());
        Assert.False(root.GetProperty("executionAuthorized").GetBoolean());Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
        Assert.Equal("research-a",root.GetProperty("scope").GetProperty("id").GetString());
        Assert.Equal("DEPARTMENT",root.GetProperty("scope").GetProperty("kind").GetString());
        Assert.Equal("SCOPED_METADATA_ONLY",root.GetProperty("status").GetString());
        Assert.Equal(64,root.GetProperty("snapshotSha256").GetString()!.Length);
        var nodes=root.GetProperty("nodes").EnumerateArray().ToArray();
        Assert.Equal(new[]{"agent-daniel","department-research-a"},nodes.Select(n=>n.GetProperty("id").GetString()).ToArray());
        var relation=root.GetProperty("relations").EnumerateArray().Single();
        Assert.Equal("MEMBER_OF",relation.GetProperty("type").GetString());
        var provenance=relation.GetProperty("provenance");
        Assert.Equal("REGISTRY",provenance.GetProperty("originType").GetString());
        Assert.Equal(new[]{"bundleSha256","expiresUtc","observedUtc","originReference","originSha256","originType","sourceId"},
            provenance.EnumerateObject().Select(p=>p.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        foreach(var hidden in new[]{"gabriel","research-b","synthetic-private-label","MARKET_DISCOVERY","PasswordHash",fixture.OwnerId.ToString()})
            Assert.DoesNotContain(hidden,json,StringComparison.OrdinalIgnoreCase);
        await using var db=fixture.Context();
        Assert.Equal(2,await db.OrganizationDepartmentAssignments.CountAsync());
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }
    [Fact]
    public async Task Noncanonical_query_alias_repeat_or_limit_does_not_return_graph()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var invalid in new[]{
            Path,Path+"?departmentId=research-a",Path+"?limit=20&departmentId=research-a",
            Path+"?departmentId=research-a&limit=0",Path+"?departmentId=research-a&limit=501",
            Path+"?departmentId=research-a&limit=020",Path+"?departmentId=research-a&limit=20&limit=20",
            Path+"?departmentId=research-a&departmentId=research-b&limit=20",
            Path+"?departmentId=research-a&limit=20&owner=admin",Path+"?DepartmentId=research-a&limit=20",
            Path+"?departmentId=%72esearch-a&limit=20",Path.Replace("/api","/API")+"?departmentId=research-a&limit=20"})
            await Expect(owner,invalid,HttpStatusCode.BadRequest);
        await Expect(owner,Request,HttpStatusCode.OK);
        using var adjacent=await owner.GetAsync("/api/admin/organization/departments");
        Assert.Equal(HttpStatusCode.OK,adjacent.StatusCode);
        using var me=await owner.GetAsync("/api/auth/me");Assert.Equal(HttpStatusCode.OK,me.StatusCode);
    }

    [Fact]
    public async Task Scope_denial_and_capacity_overflow_fail_closed_without_partial_graph()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync(twoMembers:true);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,Path+"?departmentId=unknown&limit=20",HttpStatusCode.Forbidden);
        await Expect(owner,Path+"?departmentId=inactive&limit=20",HttpStatusCode.Forbidden);
        await Expect(owner,Path+"?departmentId=research-a&limit=1",HttpStatusCode.ServiceUnavailable);
        await Expect(owner,Path+"?departmentId=research-a&limit=2",HttpStatusCode.OK);
    }

    [Fact]
    public async Task Old_schema_and_sql_table_failure_return_generic_503_never_fallback()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync(registry:false);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.GetService<IMigrator>().MigrateAsync(Registry);
        await fixture.SeedAsync();
        await Expect(owner,Request,HttpStatusCode.OK);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.OrganizationDepartmentAssignments");
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Revoked_expired_and_downgraded_owner_cookie_loses_access()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await Expect(owner,Request,HttpStatusCode.OK);
            await using(var db=fixture.Context())
                await db.UserSessions.Where(s=>s.UserId==fixture.OwnerId).ExecuteDeleteAsync();
            await Expect(owner,Request,HttpStatusCode.Unauthorized);
        }
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await using(var db=fixture.Context())
            {
                var session=await db.UserSessions.SingleAsync(x=>x.UserId==fixture.OwnerId);
                session.ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(-5);await db.SaveChangesAsync();
            }
            await Expect(owner,Request,HttpStatusCode.Unauthorized);
        }
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await using(var db=fixture.Context())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);
                user.Role=RacRoles.Operator;await db.SaveChangesAsync();
            }
            await Expect(owner,Request,HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task Sql_fault_during_cookie_session_validation_is_generic_no_store_503()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,Request,HttpStatusCode.OK);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.UserSessions");
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }

    private const string KnowledgePreflightPath="/api/admin/brain/knowledge-preflight";
    private static string KnowledgeTarget(Guid id)=>KnowledgePreflightPath+"?memoryId="+id.ToString("D");
    private static async Task<Guid> SeedKnowledgePreflightAsync(Fixture fixture)
    {
        var now=DateTimeOffset.UtcNow.AddMinutes(-2);
        const string doi="10.1234/synthetic-knowledge-private-marker";
        const string url="https://creativecommons.org/publicdomain/zero/1.0/";
        await using var db=fixture.Context();
        db.ResearchPublications.Add(new ResearchPublicationRecord{Doi=doi,Title="private-synthetic-title",AuthorsJson="[]",DiscoveredUtc=now});
        var knowledge=new ResearchKnowledgeRecord{Doi=doi,Category="METHOD",Term="Audit",Evidence="private-synthetic-evidence",ExtractedUtc=now};
        db.ResearchKnowledge.Add(knowledge);
        db.ResearchLicenses.Add(new ResearchLicenseRecord{Doi=doi,Url=url,ContentVersion="vor",ObservedUtc=now,
            EvidenceHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]{url,"vor"})))});
        await db.SaveChangesAsync();
        using var service=fixture.App.Services.CreateScope();
        var factory=service.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        var memory=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledge.Id,null,default);
        var reviews=new RacCollectiveMemoryReviewStore(factory);
        await reviews.RecordAsync(new(memory,"ana","synthetic-review-a",true),default);
        await reviews.RecordAsync(new(memory,"rebeca","synthetic-review-b",true),default);
        await reviews.RecordAsync(new(memory,"carlos","synthetic-review-c",true),default);
        return memory;
    }

    [Fact]
    public async Task Knowledge_preflight_owner_sees_only_fixed_blockers_never_retrieval()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        var memory=await SeedKnowledgePreflightAsync(fixture);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using var response=await owner.GetAsync(KnowledgeTarget(memory));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        Assert.Equal(new[]{"blockers","canPersistEmbedding","canRetrieve","licenseMetadataState","licenseVerified","recordedReviewState",
            "reviewerIdentityVerified","scopeVerified","sourceKind","status","tradingAuthorized"},
            root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal("RETRIEVAL_BLOCKED",root.GetProperty("status").GetString());
        Assert.Equal("KNOWLEDGE",root.GetProperty("sourceKind").GetString());
        Assert.Equal("REVIEW_COMPLETE",root.GetProperty("recordedReviewState").GetString());
        Assert.Equal("DECLARED_CC0_METADATA",root.GetProperty("licenseMetadataState").GetString());
        Assert.Equal(new[]{"SCOPE_ACL_REQUIRED","ABSTRACT_RIGHTS_REQUIRED","AUTHENTICATED_REVIEW_REQUIRED","EMBEDDING_RECEIPT_REQUIRED"},
            root.GetProperty("blockers").EnumerateArray().Select(x=>x.GetString()).ToArray());
        foreach(var flag in new[]{"canPersistEmbedding","canRetrieve","licenseVerified","reviewerIdentityVerified","scopeVerified","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        foreach(var marker in new[]{memory.ToString(),fixture.OwnerId.ToString(),"private-synthetic-title","private-synthetic-evidence",
            "synthetic-review-a","10.1234/synthetic-knowledge-private-marker","https://creativecommons.org","sourceSha256","vector"})
            Assert.DoesNotContain(marker,json,StringComparison.OrdinalIgnoreCase);
        await using var db=fixture.Context();
        Assert.Equal(1,await db.CollectiveMemory.CountAsync());
        Assert.Equal(3,await db.CollectiveMemoryReviews.CountAsync());
        Assert.Equal(1,await db.ResearchLicenses.CountAsync());
        Assert.False(await db.TestnetOrders.AnyAsync());
    }
    [Fact]
    public async Task Knowledge_preflight_owner_boundary_denies_other_users_and_agent_bearer()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        var target=KnowledgeTarget(Guid.NewGuid());
        using(var anon=fixture.Client())await Expect(anon,target,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,target,HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,target,HttpStatusCode.Forbidden);
        using var scope=fixture.App.Services.CreateScope();
        var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        // Disposable fixture only: active temporary homologation of a synthetic
        // leader and its generated synthetic credential, never operational.
        await new RacAgentHomologationStore(factory).StartAsync("ana",15,default);
        var credentials=new RacAgentCredentialStore(factory);
        var issued=await credentials.IssueAsync("ana",1,default);
        Assert.NotNull(await credentials.AuthenticateAsync(issued.Token,default));
        using var agent=fixture.Client();
        agent.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",issued.Token);
        await Expect(agent,target,HttpStatusCode.Unauthorized);
    }
    [Fact]
    public async Task Knowledge_preflight_canonical_guid_and_revoked_owner_are_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var id=Guid.Parse("abcdef12-3456-4789-abcd-ef1234567890");var target=KnowledgeTarget(id);
        foreach(var invalid in new[]{KnowledgePreflightPath,KnowledgeTarget(Guid.Empty),target+"&memoryId="+Guid.NewGuid(),
            target+"&scope=department",KnowledgePreflightPath+"?memoryId="+id.ToString("N"),
            KnowledgePreflightPath+"?memoryId="+id.ToString("D").ToUpperInvariant(),target.Replace("abcdef","%61bcdef"),
            target.Replace("/api","/API")})
            await Expect(owner,invalid,HttpStatusCode.BadRequest);
        using(var reply=await owner.GetAsync(target))
        {
            Assert.Equal(HttpStatusCode.OK,reply.StatusCode);Assert.True(reply.Headers.CacheControl?.NoStore);
            using var doc=JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
            Assert.Equal("UNAVAILABLE",doc.RootElement.GetProperty("sourceKind").GetString());
            Assert.Equal("RETRIEVAL_BLOCKED",doc.RootElement.GetProperty("status").GetString());
            Assert.False(doc.RootElement.GetProperty("canRetrieve").GetBoolean());
            Assert.Contains("SOURCE_METADATA_UNAVAILABLE",doc.RootElement.GetProperty("blockers").EnumerateArray().Select(x=>x.GetString()));
        }
        await using(var db=fixture.Context())
        {
            var session=await db.UserSessions.SingleAsync(x=>x.UserId==fixture.OwnerId);
            db.UserSessions.Remove(session);await db.SaveChangesAsync();
        }
        await Expect(owner,target,HttpStatusCode.Unauthorized);
    }
}