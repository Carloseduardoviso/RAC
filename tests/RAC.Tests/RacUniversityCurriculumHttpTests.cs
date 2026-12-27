using System.Net;
using System.Net.Http.Json;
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
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacUniversityCurriculumHttpTests
{
    private const string Path="/api/admin/university/curriculum";
    private const string Request=Path+"?memberId=daniel";
    private const string Registry="20261202004816_OrganizationRegistry";
    private const string SessionMigration="20261222132256_RacUserSessions";

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,Guid ownerId)
        {this.options=options;App=app;OwnerId=ownerId;}
        public RacDbContext Context()=>new(options);

        public static async Task<Fixture> CreateAsync()
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_UNIVERSITY_HTTP_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();
            app.UseRacSecurity();app.MapRacAuthentication();app.MapRacAgentAuthentication();
            var owner=Guid.NewGuid();var fixture=new Fixture(options,app,owner);
            try
            {
                await using var db=new RacDbContext(options);
                await db.GetService<IMigrator>().MigrateAsync(SessionMigration);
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
            Assert.Equal(HttpStatusCode.OK,login.StatusCode);return client;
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
        var absolute=client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target;
        using var response=await client.GetAsync(new Uri(absolute,new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        Assert.Equal(status,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if(status!=HttpStatusCode.OK)Assert.True(string.IsNullOrWhiteSpace(await response.Content.ReadAsStringAsync()));
    }

    private static async Task AssertPlan(HttpClient owner,string memberId,string role,string state,string[] expectedModules)
    {
        using var response=await owner.GetAsync(Path+"?memberId="+memberId);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Assert.Equal(new[]{"activationAuthorized","certificationAuthorized","memberId","memberState","planId","requiredModules","role","status","tradingAuthorized","trainingVerified"},
            root.EnumerateObject().Select(p=>p.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal(memberId,root.GetProperty("memberId").GetString());
        Assert.Equal(role,root.GetProperty("role").GetString());
        Assert.Equal(state,root.GetProperty("memberState").GetString());
        var canonical=RacOrganizationTrainingPolicy.Create(memberId,role);
        Assert.Equal(canonical.PlanId,root.GetProperty("planId").GetString());
        Assert.Equal(canonical.Status,root.GetProperty("status").GetString());
        Assert.Equal(expectedModules,root.GetProperty("requiredModules").EnumerateArray().Select(x=>x.GetString()).ToArray());
        foreach(var flag in new[]{"activationAuthorized","certificationAuthorized","tradingAuthorized","trainingVerified"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        foreach(var hidden in new[]{"synthetic-private-label","passwordHash","reportsTo","evidenceJson","userSession"})
            Assert.DoesNotContain(hidden,json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Anonymous_operator_and_reviewer_denied_owner_gets_only_selected_curriculum()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anonymous=fixture.Client())await Expect(anonymous,Request,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Request,HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Request,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await AssertPlan(owner,"daniel","MARKET_DISCOVERY","REGISTERED",
            ["SECURITY_AND_SCOPE","RISK_AND_EMERGENCY_STOP","RECOVERY_AND_IDEMPOTENCY","COLLECTIVE_MEMORY_PROVENANCE","PUBLIC_DATA_INTEGRITY","COVERAGE_AND_STALENESS"]);
        await using var db=fixture.Context();
        Assert.Equal(21,await db.OrganizationMembers.CountAsync());
        Assert.Equal(21,await db.OrganizationLifecycle.CountAsync());
        Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
    }

    [Fact]
    public async Task Pending_member_curriculum_is_not_verification_certification_or_activation()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var scope=fixture.App.Services.CreateScope())
        {
            var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
            Assert.True(await new RacOrganizationProvisioningStore(factory).RegisterAsync("virtual-training","synthetic-private-label","AUDIT",default));
        }
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await AssertPlan(owner,"virtual-training","AUDIT","PENDING_HOMOLOGATION",
            ["SECURITY_AND_SCOPE","RISK_AND_EMERGENCY_STOP","RECOVERY_AND_IDEMPOTENCY","COLLECTIVE_MEMORY_PROVENANCE","EVIDENCE_INTEGRITY","AUDIT_TRAIL"]);
        await Expect(owner,Path+"?memberId=virtual-unknown",HttpStatusCode.Forbidden);
        await using var db=fixture.Context();
        Assert.Equal(22,await db.OrganizationMembers.CountAsync());
        Assert.Equal(22,await db.OrganizationLifecycle.CountAsync());
        Assert.False(await db.TestnetOrders.AnyAsync());Assert.False(await db.Orders.AnyAsync());
    }

    [Fact]
    public async Task Noncanonical_queries_and_body_rejected_without_affecting_adjacent_routes()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var invalid in new[]{Path,Path+"?memberId=",Path+"?memberId=Daniel",
            Path+"?MemberId=daniel",Path+"?memberId=%64aniel",Path+"?memberId=daniel&memberId=gabriel",
            Path+"?memberId=daniel&role=RISK",Path+"?memberId="+new string('a',81),
            Path.Replace("/api","/API")+"?memberId=daniel",Path+"?memberId=daniel%20"})
            await Expect(owner,invalid,HttpStatusCode.BadRequest);
        using(var request=new HttpRequestMessage(HttpMethod.Get,Request){Content=new StringContent("{}")})
        using(var response=await owner.SendAsync(request))
        {Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);}
        await Expect(owner,Request,HttpStatusCode.OK);
        using var me=await owner.GetAsync("/api/auth/me");Assert.Equal(HttpStatusCode.OK,me.StatusCode);
    }

    [Fact]
    public async Task Missing_registry_migration_and_sql_fault_are_generic_503_not_fallback()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,Request,HttpStatusCode.OK);
        await using(var db=fixture.Context())
        {
            // Discardable fixture only: missing migration ledger entry cannot be treated as evidence.
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [__EFMigrationsHistory] WHERE MigrationId={Registry}");
        }
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.UserSessions");
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Revoked_expired_or_downgraded_owner_cookie_loses_access()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await Expect(owner,Request,HttpStatusCode.OK);
            await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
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
                var user=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);user.Role=RacRoles.Operator;await db.SaveChangesAsync();
            }
            await Expect(owner,Request,HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task Malformed_persisted_role_does_not_infer_curriculum()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="daniel");member.Role="RESEARCH";await db.SaveChangesAsync();
        }
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }
    private const string LeadershipEvidencePath="/api/admin/university/leadership-task-evidence";
    private static string LeadershipEvidenceRequest(string leader="rebeca") =>
        LeadershipEvidencePath+"?leaderId="+leader+"&from=2020-01-01&until=2020-02-01";

    [Fact]
    public async Task Leadership_task_evidence_is_owner_only_and_returns_aggregate_snapshot_not_approval()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anonymous=fixture.Client()) await Expect(anonymous,LeadershipEvidenceRequest(),HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator)) await Expect(op,LeadershipEvidenceRequest(),HttpStatusCode.Forbidden);
        using(var reviewer=await fixture.LoginAsync(RacRoles.RiskReviewer)) await Expect(reviewer,LeadershipEvidenceRequest(),HttpStatusCode.Forbidden);
        var completed=Guid.NewGuid();var reported=Guid.NewGuid();
        var instant=new DateTimeOffset(2020,1,9,12,0,0,TimeSpan.Zero);
        await using(var db=fixture.Context())
        {
            RacAgentTaskRecord Row(Guid id,string leader,string specialist,string state,DateTimeOffset at)=>new()
                {Id=id,Leader=leader,Specialist=specialist,Description="PRIVATE_SYNTHETIC_TASK",Status=state,Attempts=state=="Pending"?0:1,UpdatedUtc=at};
            db.AgentTasks.AddRange(Row(completed,"rebeca","daniel","Completed",instant),
                Row(Guid.NewGuid(),"rebeca","gabriel","Completed",instant),
                Row(Guid.NewGuid(),"rebeca","daniel","Failed",instant),
                Row(Guid.NewGuid(),"rebeca","daniel","Pending",instant),
                Row(Guid.NewGuid(),"carlos","rafael","Completed",instant),
                Row(Guid.NewGuid(),"rebeca","daniel","Completed",new(2020,2,1,0,0,0,TimeSpan.Zero)));
            db.AgentMessages.Add(new RacAgentMessageRecord{Id=reported,CorrelationId=completed,Sender="daniel",
                Recipient="rebeca",Kind="Report",Content="PRIVATE_SYNTHETIC_REPORT",CreatedUtc=instant});
            await db.SaveChangesAsync();
        }
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using var response=await owner.GetAsync(LeadershipEvidenceRequest());
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Assert.Equal(new[]{"acceptedDeliveries","activationAuthorized","actualComputeCost","completed","completedWithReport","failed","from","independentReviewVerified","leaderId","open","promotionAuthorized","status","taskCount","tradingAuthorized","until"},
            root.EnumerateObject().Select(p=>p.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal("rebeca",root.GetProperty("leaderId").GetString());
        Assert.Equal("2020-01-01",root.GetProperty("from").GetString());Assert.Equal("2020-02-01",root.GetProperty("until").GetString());
        Assert.Equal("CURRENT_TASK_STATE_SNAPSHOT_NOT_INDEPENDENT_REVIEW",root.GetProperty("status").GetString());
        Assert.Equal(4,root.GetProperty("taskCount").GetInt32());Assert.Equal(2,root.GetProperty("completed").GetInt32());
        Assert.Equal(1,root.GetProperty("completedWithReport").GetInt32());Assert.Equal(1,root.GetProperty("failed").GetInt32());
        Assert.Equal(1,root.GetProperty("open").GetInt32());Assert.Equal(JsonValueKind.Null,root.GetProperty("actualComputeCost").ValueKind);
        Assert.Equal(JsonValueKind.Null,root.GetProperty("acceptedDeliveries").ValueKind);
        foreach(var flag in new[]{"independentReviewVerified","activationAuthorized","promotionAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        foreach(var hidden in new[]{"PRIVATE_SYNTHETIC",completed.ToString(),reported.ToString(),"daniel","gabriel","carlos","evidenceSha256"})
            Assert.DoesNotContain(hidden,json,StringComparison.OrdinalIgnoreCase);
        await using var check=fixture.Context();Assert.Equal(6,await check.AgentTasks.CountAsync());Assert.Equal(1,await check.AgentMessages.CountAsync());
        Assert.False(await check.Orders.AnyAsync());Assert.False(await check.TestnetOrders.AnyAsync());
    }

    [Fact]
    public async Task Leadership_task_evidence_rejects_aliases_invalid_periods_and_body()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var path=LeadershipEvidenceRequest();
        foreach(var target in new[]{path.Replace("leaderId","LeaderId"),path.Replace("rebeca","Rebeca"),path.Replace("rebeca","%72ebeca"),
            path+"&leaderId=rebeca",path.Replace("2020-01-01","2020-01-1"),path.Replace("2020-02-01","2019-01-01"),
            path.Replace("2020-02-01","2022-02-01"),path.Replace("2020-01-01","2020-02-01"),path.Replace("2020-01-01","2020-01-32"),
            path.Replace("2020-02-01","9999-01-01"),path.Replace("2020-01-01","2020-01-01T00:00:00Z"),path.Replace("/api","/API")})
            await Expect(owner,target,HttpStatusCode.BadRequest);
        using(var request=new HttpRequestMessage(HttpMethod.Get,path){Content=new StringContent("{}")})
        using(var response=await owner.SendAsync(request))
            Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);
        await Expect(owner,path,HttpStatusCode.OK);
        await Expect(owner,Request,HttpStatusCode.OK);
    }

    [Fact]
    public async Task Leadership_task_evidence_rejects_unknown_leader_malformed_attribution_and_revoked_session()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,LeadershipEvidenceRequest("daniel"),HttpStatusCode.ServiceUnavailable);
        await Expect(owner,LeadershipEvidenceRequest("unknown"),HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())
        {
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="rafael",
                Description="PRIVATE_SYNTHETIC_TASK",Status="Completed",Attempts=1,UpdatedUtc=new(2020,1,9,12,0,0,TimeSpan.Zero)});
            await db.SaveChangesAsync();
        }
        await Expect(owner,LeadershipEvidenceRequest(),HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Expect(owner,LeadershipEvidenceRequest(),HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("completed-without-attempt")]
    [InlineData("running-without-lease")]
    [InlineData("pending-exhausted")]
    [InlineData("default-report-time")]
    public async Task Leadership_task_evidence_invalid_lifecycle_is_fail_closed_without_private_data(string fault)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var row=new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="PRIVATE_SYNTHETIC_TASK",
            Status="Completed",Attempts=1,UpdatedUtc=new(2020,1,9,12,0,0,TimeSpan.Zero)};
        await using(var db=fixture.Context())
        {
            if(fault=="completed-without-attempt")row.Attempts=0;
            else if(fault=="running-without-lease")row.Status="Running";
            else if(fault=="pending-exhausted"){row.Status="Pending";row.Attempts=RacTaskLifecycle.MaxAttempts;}
            else if(fault=="default-report-time")
                db.AgentMessages.Add(new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=row.Id,Sender="daniel",
                    Recipient="rebeca",Kind="Report",Content="PRIVATE_SYNTHETIC_REPORT",CreatedUtc=default});
            else throw new ArgumentOutOfRangeException(nameof(fault));
            db.AgentTasks.Add(row);await db.SaveChangesAsync();
        }
        await Expect(owner,LeadershipEvidenceRequest(),HttpStatusCode.ServiceUnavailable);
        await using var check=fixture.Context();
        Assert.Equal(1,await check.AgentTasks.CountAsync());Assert.Equal(fault=="default-report-time"?1:0,await check.AgentMessages.CountAsync());
        Assert.False(await check.Orders.AnyAsync());Assert.False(await check.TestnetOrders.AnyAsync());
    }
}
