using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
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

public sealed class RacUniversityPracticeEvidenceHttpTests
{
    private const string Path="/api/admin/university/practice-evidence";
    private const string Selected="daniel";
    private const string Module="SECURITY_AND_SCOPE";
    private const string OtherModule="RISK_AND_EMERGENCY_STOP";
    private const string AssessmentMigration="20261222184309_OrganizationTrainingAssessmentAudit";
    private const string Earlier="20261222182415_OrganizationDepartmentRegistry";
    private const string Request=Path+"?memberId="+Selected+"&moduleId="+Module;

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}
        public Guid ReviewerId{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,Guid ownerId,Guid reviewerId)
        {this.options=options;App=app;OwnerId=ownerId;ReviewerId=reviewerId;}
        public RacDbContext Context()=>new(options);

        public static async Task<Fixture> CreateAsync(bool assessment=true)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_UNIVERSITY_PRACTICE_TEST_"+Guid.NewGuid().ToString("N"),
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
            var owner=Guid.NewGuid();var reviewer=Guid.NewGuid();var fixture=new Fixture(options,app,owner,reviewer);
            try
            {
                await using var db=new RacDbContext(options);
                await db.GetService<IMigrator>().MigrateAsync(assessment?AssessmentMigration:Earlier);
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?owner:role==RacRoles.RiskReviewer?reviewer:Guid.NewGuid(),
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

        private static RacOrganizationTrainingPolicy.Observation[] Observe(RacOrganizationTrainingPolicy.Plan plan,
            IReadOnlyList<(string Module,bool Passed)> evidence,int index,DateTimeOffset at)
            =>evidence.Select((item,i)=>new RacOrganizationTrainingPolicy.Observation(item.Module,
                (index*10+i+1).ToString("X64"),item.Passed,at,plan.PlanId)).ToArray();

        public async Task RecordAsync(string memberId,string role,int index,params (string Module,bool Passed)[] evidence)
        {
            var plan=RacOrganizationTrainingPolicy.Create(memberId,role);
            using var scope=App.Services.CreateScope();
            var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{
                new Claim(ClaimTypes.NameIdentifier,ReviewerId.ToString("D")),
                new Claim(ClaimTypes.Name,RacRoles.RiskReviewer),
                new Claim(ClaimTypes.Role,RacRoles.RiskReviewer)
            },"isolated-test"));
            var store=new RacOrganizationTrainingAssessmentStore(factory,TimeProvider.System);
            var observations=Observe(plan,evidence,index,DateTimeOffset.UtcNow.AddMinutes(-2));
            var receipt=await store.RecordAsync(principal,memberId,observations,default);
            Assert.True(receipt.Created);Assert.Equal("DECLARED_UNVERIFIED",receipt.VerificationStatus);
            Assert.False(receipt.ActivationAuthorized);Assert.False(receipt.TradingAuthorized);
        }

        public RacOrganizationTrainingAssessmentRecord CanonicalRow(string member,string role,int index,bool passed=true)
        {
            var plan=RacOrganizationTrainingPolicy.Create(member,role);var now=DateTimeOffset.UtcNow.AddMinutes(-1);
            var observations=Observe(plan,[(Module,passed)],index,now.AddSeconds(-5));
            var canonical=RacOrganizationTrainingDeclarationIntegrity.Create(plan,ReviewerId,observations,now);
            return new RacOrganizationTrainingAssessmentRecord{AssessmentSha256=canonical.AssessmentSha256,
                MemberId=member,PlanId=plan.PlanId,SubmittedById=ReviewerId,
                AssessmentStatus=canonical.AssessmentStatus,VerificationStatus="DECLARED_UNVERIFIED",
                EvidenceJson=canonical.EvidenceJson,RecordedUtc=now};
        }

        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();}
        }
    }

    private static string Target(string member,string module)=>Path+"?memberId="+member+"&moduleId="+module;
    private static async Task Expect(HttpClient client,string target,HttpStatusCode status)
    {
        var absolute=client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target;
        using var response=await client.GetAsync(new Uri(absolute,new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        Assert.Equal(status,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        if(status!=HttpStatusCode.OK)Assert.True(string.IsNullOrWhiteSpace(await response.Content.ReadAsStringAsync()));
    }
    private static async Task AssertReport(HttpClient owner,Fixture fixture,string member,string role,string module,
        int declarations,int moduleDeclarations,int passed,int failed,string moduleStatus,bool integrity)
    {
        using var response=await owner.GetAsync(Target(member,module));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Assert.Equal(new[]{"activationAuthorized","certificationAuthorized","declarationCount","declarationIntegrityVerified",
            "declaredFailedCount","declaredPassedCount","lessonValidated","memberId","moduleDeclarationCount","moduleId",
            "moduleStatus","planId","practiceVerified","status","tradingAuthorized"},
            root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal(member,root.GetProperty("memberId").GetString());Assert.Equal(module,root.GetProperty("moduleId").GetString());
        Assert.Equal(RacOrganizationTrainingPolicy.Create(member,role).PlanId,root.GetProperty("planId").GetString());
        Assert.Equal("AUTHENTICATED_EVIDENCE_REQUIRED",root.GetProperty("status").GetString());
        Assert.Equal(moduleStatus,root.GetProperty("moduleStatus").GetString());
        Assert.Equal(declarations,root.GetProperty("declarationCount").GetInt32());
        Assert.Equal(moduleDeclarations,root.GetProperty("moduleDeclarationCount").GetInt32());
        Assert.Equal(passed,root.GetProperty("declaredPassedCount").GetInt32());
        Assert.Equal(failed,root.GetProperty("declaredFailedCount").GetInt32());
        Assert.Equal(integrity,root.GetProperty("declarationIntegrityVerified").GetBoolean());
        foreach(var flag in new[]{"activationAuthorized","certificationAuthorized","lessonValidated","practiceVerified","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        foreach(var hidden in new[]{fixture.OwnerId.ToString(),fixture.ReviewerId.ToString(),"EvidenceJson","EvidenceSha256","SubmittedById",
            "AssessmentSha256","MEMORY_PRIVATE","observations","humanReviewerId",(11).ToString("X64")})
            Assert.DoesNotContain(hidden,json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Anonymous_operator_and_risk_reviewer_denied_empty_is_not_verified()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anonymous=fixture.Client())await Expect(anonymous,Request,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Request,HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Request,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await AssertReport(owner,fixture,Selected,"MARKET_DISCOVERY",Module,0,0,0,0,"NO_DECLARATION",false);
        await using var db=fixture.Context();
        Assert.Empty(await db.OrganizationTrainingAssessments.ToListAsync());
        Assert.Empty(await db.AgentCredentials.ToListAsync());Assert.Empty(await db.Orders.ToListAsync());
        Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Current_plan_module_counts_distinct_declarations_not_other_members_or_old_plans()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.RecordAsync(Selected,"MARKET_DISCOVERY",1,(Module,true));
        await fixture.RecordAsync(Selected,"MARKET_DISCOVERY",2,(Module,false));
        await fixture.RecordAsync(Selected,"MARKET_DISCOVERY",3,(OtherModule,true));
        var plan=RacOrganizationTrainingPolicy.Create(Selected,"MARKET_DISCOVERY");
        await fixture.RecordAsync(Selected,"MARKET_DISCOVERY",4,plan.RequiredModules.Select(x=>(x,true)).ToArray());
        await fixture.RecordAsync("gabriel","QUANTITATIVE_RESEARCH",5,(Module,false));
        await using(var db=fixture.Context())
        {
            // A declaration from another plan must not contaminate this projection.
            // Fixture-only deliberately malformed historic row.
            var old=fixture.CanonicalRow(Selected,"MARKET_DISCOVERY",6);
            old.PlanId=new string('F',64);old.EvidenceJson="MEMORY_PRIVATE_OLD_PLAN";
            db.OrganizationTrainingAssessments.Add(old);await db.SaveChangesAsync();
        }
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        // All four declarations are intact, only three mention this module.
        // One entire curriculum was declared passed, not verified or certified.
        await AssertReport(owner,fixture,Selected,"MARKET_DISCOVERY",Module,4,3,2,1,"MIXED_DECLARATIONS",true);
        await AssertReport(owner,fixture,Selected,"MARKET_DISCOVERY",OtherModule,4,2,2,0,"DECLARED_PASSED_ONLY",true);
        await AssertReport(owner,fixture,"gabriel","QUANTITATIVE_RESEARCH",Module,1,1,0,1,"DECLARED_FAILED_ONLY",true);
        await AssertReport(owner,fixture,"gabriel","QUANTITATIVE_RESEARCH",OtherModule,1,0,0,0,"NO_DECLARATION",true);
        await using var check=fixture.Context();
        Assert.Equal(6,await check.OrganizationTrainingAssessments.CountAsync());
        Assert.Equal(21,await check.OrganizationMembers.CountAsync());
        Assert.Empty(await check.AgentCredentials.ToListAsync());Assert.Empty(await check.Orders.ToListAsync());
        Assert.Empty(await check.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Noncanonical_query_body_and_scope_mismatches_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var raw in new[]{Path,Path+"?memberId=daniel",Path+"?moduleId="+Module+"&memberId=daniel",
            Target("Daniel",Module),Target("%64aniel",Module),Target("daniel","security_and_scope"),
            Target("daniel","%53ECURITY_AND_SCOPE"),Target("daniel",Module)+"&moduleId="+Module,
            Target("daniel",Module)+"&memberId=gabriel",Target("daniel",Module)+"&memoryId=abc",
            Target("daniel",Module)+"&planId=abc",Target("daniel",new string('A',81)),
            Path.Replace("/api","/API")+"?memberId=daniel&moduleId="+Module})
            await Expect(owner,raw,HttpStatusCode.BadRequest);
        using(var request=new HttpRequestMessage(HttpMethod.Get,Request){Content=new StringContent("{}")})
        using(var response=await owner.SendAsync(request))
        {Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);}
        await Expect(owner,Target("virtual-unknown",Module),HttpStatusCode.Forbidden);
        await Expect(owner,Target(Selected,"PAPER_SIMULATION_ONLY"),HttpStatusCode.Forbidden);
        await Expect(owner,Request,HttpStatusCode.OK);
        using var curriculum=await owner.GetAsync("/api/admin/university/curriculum?memberId=daniel");
        Assert.Equal(HttpStatusCode.OK,curriculum.StatusCode);
    }

    [Fact]
    public async Task Old_schema_and_authentication_sql_fault_are_generic_503()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync(assessment:false);using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.GetService<IMigrator>().MigrateAsync(AssessmentMigration);
        await Expect(owner,Request,HttpStatusCode.OK);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.UserSessions");
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Conflicting_and_oversize_rows_fail_closed_without_partial_counts()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.RecordAsync(Selected,"MARKET_DISCOVERY",1,(Module,true));
        await fixture.RecordAsync("gabriel","QUANTITATIVE_RESEARCH",2,(Module,true));
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await AssertReport(owner,fixture,Selected,"MARKET_DISCOVERY",Module,1,1,1,0,"DECLARED_PASSED_ONLY",true);
        await using(var db=fixture.Context())
        {
            var altered=fixture.CanonicalRow(Selected,"MARKET_DISCOVERY",3);
            altered.EvidenceJson+=" "; // canonical bytes conflict; append-only trigger cannot prevent bad inserts
            var oversize=fixture.CanonicalRow("gabriel","QUANTITATIVE_RESEARCH",4);
            oversize.EvidenceJson=new string('X',RacOrganizationTrainingDeclarationIntegrity.MaxJsonChars+1);
            db.OrganizationTrainingAssessments.AddRange(altered,oversize);await db.SaveChangesAsync();
        }
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
        await Expect(owner,Target("gabriel",Module),HttpStatusCode.ServiceUnavailable);
        await using var check=fixture.Context();Assert.Equal(4,await check.OrganizationTrainingAssessments.CountAsync());
        Assert.Empty(await check.Orders.ToListAsync());Assert.Empty(await check.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Scope_capacity_exceeded_never_returns_truncated_or_fabricated_status()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            db.OrganizationTrainingAssessments.AddRange(Enumerable.Range(1,100)
                .Select(i=>fixture.CanonicalRow(Selected,"MARKET_DISCOVERY",i)));
            await db.SaveChangesAsync();
        }
        await AssertReport(owner,fixture,Selected,"MARKET_DISCOVERY",Module,100,100,100,0,"DECLARED_PASSED_ONLY",true);
        await using(var db=fixture.Context())
        {db.OrganizationTrainingAssessments.Add(fixture.CanonicalRow(Selected,"MARKET_DISCOVERY",101));await db.SaveChangesAsync();}
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
        await AssertReport(owner,fixture,"gabriel","QUANTITATIVE_RESEARCH",Module,0,0,0,0,"NO_DECLARATION",false);
    }

    [Fact]
    public async Task Revoked_expired_or_downgraded_session_loses_practice_evidence_access()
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
}
