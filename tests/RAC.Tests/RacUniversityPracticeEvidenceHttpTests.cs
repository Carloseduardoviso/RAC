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


    private const string Retraining="/api/admin/university/retraining?memberId=daniel";

    [Fact]
    public async Task Retraining_empty_owner_only_and_no_authority()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anonymous=fixture.Client())await Expect(anonymous,Retraining,HttpStatusCode.Unauthorized);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Retraining,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using var response=await owner.GetAsync(Retraining);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root=doc.RootElement;
        Assert.Equal("NO_DECLARATIONS",root.GetProperty("status").GetString());
        Assert.Equal(90,root.GetProperty("reviewHorizonDays").GetInt32());
        Assert.Equal(0,root.GetProperty("declarationCount").GetInt32());
        Assert.False(root.GetProperty("declarationIntegrityVerified").GetBoolean());
        Assert.False(root.GetProperty("knownSyntheticArtifactDeclared").GetBoolean());
        foreach(var module in root.GetProperty("modules").EnumerateArray())
        {
            Assert.Equal("NO_DECLARATIONS",module.GetProperty("status").GetString());
            Assert.Equal(0,module.GetProperty("recentPassedCount").GetInt32());
        }
        foreach(var flag in new[]{"practiceVerified","independentReviewVerified","certificationAuthorized","careerAuthorized","activationAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        await using var db=fixture.Context();
        Assert.Empty(await db.OrganizationTrainingAssessments.ToListAsync());
        Assert.Empty(await db.AgentCredentials.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Retraining_preserves_recent_and_stale_failures_and_detects_reused_and_historic_synthetic_hashes()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        var plan=RacOrganizationTrainingPolicy.Create(Selected,"MARKET_DISCOVERY");var now=DateTimeOffset.UtcNow.AddMinutes(-1);
        RacOrganizationTrainingAssessmentRecord Row(string module,string digest,bool passed,DateTimeOffset observed)
        {
            var canonical=RacOrganizationTrainingDeclarationIntegrity.Create(plan,fixture.ReviewerId,
                [new(module,digest,passed,observed,plan.PlanId)],now);
            return new(){AssessmentSha256=canonical.AssessmentSha256,MemberId=plan.MemberId,PlanId=plan.PlanId,
                SubmittedById=fixture.ReviewerId,AssessmentStatus=canonical.AssessmentStatus,VerificationStatus="DECLARED_UNVERIFIED",
                EvidenceJson=canonical.EvidenceJson,RecordedUtc=now};
        }
        var repeated=new string('A',64);
        var synthetic=RacOrganizationTrainingExercise.Run(plan).EvidenceSha256;
        await using(var db=fixture.Context())
        {
            db.OrganizationTrainingAssessments.AddRange(
                Row(Module,repeated,true,now.AddDays(-1)),
                Row(Module,repeated,false,now.AddDays(-2)),
                Row(Module,new string('B',64),true,now.AddDays(-91)),
                Row(Module,new string('C',64),false,now.AddDays(-91)),
                Row(OtherModule,synthetic,true,now.AddDays(-1)));
            var old=fixture.CanonicalRow(Selected,"MARKET_DISCOVERY",99);
            old.PlanId=new string('F',64);old.EvidenceJson="PRIVATE_OLD_PLAN";
            db.OrganizationTrainingAssessments.Add(old);await db.SaveChangesAsync();
        }
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using var response=await owner.GetAsync(Retraining);Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Assert.Equal(new[]{"activationAuthorized","careerAuthorized","certificationAuthorized","declarationCount","declarationIntegrityVerified",
            "independentReviewVerified","knownSyntheticArtifactDeclared","memberId","modules","planId","practiceVerified",
            "reviewHorizonDays","status","tradingAuthorized"},root.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("REVIEW_AND_RETRAINING_RECOMMENDED",root.GetProperty("status").GetString());
        Assert.Equal(5,root.GetProperty("declarationCount").GetInt32());Assert.True(root.GetProperty("declarationIntegrityVerified").GetBoolean());
        Assert.True(root.GetProperty("knownSyntheticArtifactDeclared").GetBoolean());
        var module=root.GetProperty("modules").EnumerateArray().Single(x=>x.GetProperty("moduleId").GetString()==Module);
        Assert.Equal("REVIEW_AND_RETRAINING_RECOMMENDED",module.GetProperty("status").GetString());
        Assert.Equal(1,module.GetProperty("recentPassedCount").GetInt32());Assert.Equal(1,module.GetProperty("recentFailedCount").GetInt32());
        Assert.Equal(1,module.GetProperty("stalePassedCount").GetInt32());Assert.Equal(1,module.GetProperty("staleFailedCount").GetInt32());
        Assert.Equal(2,module.GetProperty("reusedDigestObservationCount").GetInt32());
        foreach(var secret in new[]{repeated,synthetic,fixture.ReviewerId.ToString(),"PRIVATE_OLD_PLAN","ObservedUtc","EvidenceSha256","SubmittedById"})
            Assert.DoesNotContain(secret,json,StringComparison.OrdinalIgnoreCase);
        foreach(var flag in new[]{"practiceVerified","independentReviewVerified","certificationAuthorized","careerAuthorized","activationAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        await using var check=fixture.Context();Assert.Equal(6,await check.OrganizationTrainingAssessments.CountAsync());
        Assert.Empty(await check.AgentCredentials.ToListAsync());Assert.Empty(await check.Orders.ToListAsync());
    }

    [Fact]
    public async Task Retraining_scope_and_integrity_fail_closed_and_session_rechecked()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var target in new[]{Retraining.Replace("daniel","Daniel"),Retraining.Replace("daniel","%64aniel"),
            Retraining+"&planId=abc",Retraining+"&memberId=gabriel",Retraining+"&horizonDays=1"})
            await Expect(owner,target,HttpStatusCode.BadRequest);
        await Expect(owner,Retraining.Replace("daniel","unknown-member"),HttpStatusCode.Forbidden);
        await Expect(owner,Retraining,HttpStatusCode.OK);
        await using(var db=fixture.Context())
        {
            var tampered=fixture.CanonicalRow(Selected,"MARKET_DISCOVERY",1);tampered.EvidenceJson+=" ";
            db.OrganizationTrainingAssessments.Add(tampered);await db.SaveChangesAsync();
        }
        await Expect(owner,Retraining,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Expect(owner,Retraining,HttpStatusCode.Unauthorized);
    }

    private const string Intake="/api/admin/university/practice-declarations";
    private static string Payload(string member="daniel",string? planId=null,string module="SECURITY_AND_SCOPE",
        bool passed=true,string? digest=null,string? observed=null,bool ack=true)
    {
        planId??=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY").PlanId;
        return JsonSerializer.Serialize(new{memberId=member,planId,captureAcknowledged=ack,
            observations=new[]{new{moduleId=module,evidenceSha256=digest??new string('A',64),passed,
                observedUtc=observed??DateTimeOffset.UtcNow.AddMinutes(-1).UtcDateTime.ToString("O")}}});
    }
    private static async Task<string> Post(HttpClient client,string body,HttpStatusCode status,string target=Intake)
    {
        using var content=new StringContent(body,System.Text.Encoding.UTF8,"application/json");
        using var response=await client.PostAsync(target,content);
        Assert.Equal(status,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();
        if(status!=HttpStatusCode.OK)Assert.True(string.IsNullOrWhiteSpace(json));
        return json;
    }
    private static (string Hash,bool Created) Receipt(string json,string assessmentStatus)
    {
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Assert.Equal(new[]{"activationAuthorized","assessmentSha256","assessmentStatus","certificationAuthorized","created",
            "originVerified","practiceVerified","tradingAuthorized","verificationStatus"},
            root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal(assessmentStatus,root.GetProperty("assessmentStatus").GetString());
        Assert.Equal("DECLARED_UNVERIFIED",root.GetProperty("verificationStatus").GetString());
        foreach(var flag in new[]{"originVerified","practiceVerified","certificationAuthorized","activationAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        return(root.GetProperty("assessmentSha256").GetString()!,root.GetProperty("created").GetBoolean());
    }

    [Fact]
    public async Task Intake_reviewer_authentication_idempotency_and_owner_readback_without_authority()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();var body=Payload();
        using(var anon=f.Client())await Post(anon,body,HttpStatusCode.Unauthorized);
        using(var op=await f.LoginAsync(RacRoles.Operator))await Post(op,body,HttpStatusCode.Forbidden);
        using var reviewer=await f.LoginAsync(RacRoles.RiskReviewer);
        var first=Receipt(await Post(reviewer,body,HttpStatusCode.OK),"TRAINING_INCOMPLETE");
        Assert.True(first.Created);
        var repeat=Receipt(await Post(reviewer,body,HttpStatusCode.OK),"TRAINING_INCOMPLETE");
        Assert.False(repeat.Created);Assert.Equal(first.Hash,repeat.Hash);
        await Expect(reviewer,Request,HttpStatusCode.Forbidden);
        using var owner=await f.LoginAsync(RacRoles.Administrator);
        var negative=Receipt(await Post(owner,Payload(passed:false,digest:new string('B',64)),HttpStatusCode.OK),"RETRAINING_REQUIRED");
        Assert.True(negative.Created);
        await AssertReport(owner,f,Selected,"MARKET_DISCOVERY",Module,2,2,1,1,"MIXED_DECLARATIONS",true);
        await using var db=f.Context();
        var rows=await db.OrganizationTrainingAssessments.AsNoTracking().ToArrayAsync();
        Assert.Equal(2,rows.Length);Assert.Contains(rows,x=>x.SubmittedById==f.ReviewerId);Assert.Contains(rows,x=>x.SubmittedById==f.OwnerId);
        Assert.All(rows,x=>Assert.Equal("DECLARED_UNVERIFIED",x.VerificationStatus));
        Assert.Equal(21,await db.OrganizationMembers.CountAsync());Assert.Equal(21,await db.OrganizationLifecycle.CountAsync());
        Assert.Empty(await db.AgentCredentials.ToListAsync());Assert.Empty(await db.AgentTasks.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Intake_rejects_ambiguous_body_stale_plan_and_no_ack_or_csrf()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();using var reviewer=await f.LoginAsync(RacRoles.RiskReviewer);
        var valid=Payload();
        reviewer.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        await Post(reviewer,valid,HttpStatusCode.Forbidden);
        reviewer.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
        foreach(var invalid in new[]{Payload(ack:false),Payload(member:"Daniel"),Payload(digest:new string('a',64)),
            Payload(observed:"2026-01-01"),valid.Replace("\"captureAcknowledged\":true","\"captureAcknowledged\":true,\"captureAcknowledged\":true"),
            valid.Replace("\"passed\":true","\"passed\":true,\"passed\":false"),valid.Insert(1,"\"actorId\":\"private\","),
            valid.Replace("\"passed\":true","\"passed\":\"true\""),new string('x',8193)})
            await Post(reviewer,invalid,HttpStatusCode.BadRequest);
        await Post(reviewer,valid,HttpStatusCode.BadRequest,Intake+"?memberId=daniel");
        await Post(reviewer,Payload(planId:new string('F',64)),HttpStatusCode.Forbidden);
        await Post(reviewer,Payload(member:"virtual-missing"),HttpStatusCode.Forbidden);
        await Post(reviewer,Payload(module:"ALIEN_MODULE"),HttpStatusCode.BadRequest);
        await Post(reviewer,Payload(observed:DateTimeOffset.UtcNow.AddMinutes(10).UtcDateTime.ToString("O")),HttpStatusCode.BadRequest);
        await using var db=f.Context();Assert.Empty(await db.OrganizationTrainingAssessments.ToListAsync());
    }

    [Fact]
    public async Task Intake_revoked_session_and_schema_or_corruption_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using(var f=await Fixture.CreateAsync(assessment:false))
        using(var reviewer=await f.LoginAsync(RacRoles.RiskReviewer))
            await Post(reviewer,Payload(),HttpStatusCode.ServiceUnavailable);
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            var row=fixture.CanonicalRow(Selected,"MARKET_DISCOVERY",1);row.EvidenceJson="INVALID_FIXTURE";
            db.OrganizationTrainingAssessments.Add(row);await db.SaveChangesAsync();
        }
        await Post(owner,Payload(),HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())
            await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Post(owner,Payload(),HttpStatusCode.Unauthorized);
        await using var check=fixture.Context();Assert.Equal(1,await check.OrganizationTrainingAssessments.CountAsync());
    }

    [Fact]
    public async Task Intake_current_plan_cap_preserves_idempotent_retry_and_prevents_overflow()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();using var reviewer=await f.LoginAsync(RacRoles.RiskReviewer);
        var valid=Payload();var first=Receipt(await Post(reviewer,valid,HttpStatusCode.OK),"TRAINING_INCOMPLETE");
        await using(var db=f.Context())
        {
            for(int i=0;i<99;i++)db.OrganizationTrainingAssessments.Add(f.CanonicalRow(Selected,"MARKET_DISCOVERY",100+i));
            await db.SaveChangesAsync();
        }
        var replay=Receipt(await Post(reviewer,valid,HttpStatusCode.OK),"TRAINING_INCOMPLETE");
        Assert.False(replay.Created);Assert.Equal(first.Hash,replay.Hash);
        await Post(reviewer,Payload(digest:new string('C',64)),HttpStatusCode.ServiceUnavailable);
        await using var check=f.Context();Assert.Equal(100,await check.OrganizationTrainingAssessments.CountAsync());
    }

    [Fact]
    public async Task Intake_self_reviewer_identity_denied_without_write()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();
        await using(var db=f.Context())
        {
            var user=await db.Users.SingleAsync(x=>x.Id==f.ReviewerId);
            user.UserName=Selected;user.NormalizedUserName=Selected.ToUpperInvariant();await db.SaveChangesAsync();
        }
        using var self=await f.LoginAsync(Selected);
        await Post(self,Payload(),HttpStatusCode.Forbidden);
        await using var check=f.Context();Assert.Empty(await check.OrganizationTrainingAssessments.ToListAsync());
    }

    private sealed class ExpiringClock(DateTimeOffset first,DateTimeOffset expired):TimeProvider
    {
        private int reads;
        public override DateTimeOffset GetUtcNow()=>Interlocked.Increment(ref reads)<=2?first:expired;
    }

    [Fact]
    public async Task Intake_transaction_rechecks_session_and_rolls_back_after_save_if_expired()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();using var reviewer=await f.LoginAsync(RacRoles.RiskReviewer);
        var now=DateTimeOffset.UtcNow;
        ClaimsPrincipal principal;
        DateTimeOffset expires;
        await using(var db=f.Context())
        {
            var user=await db.Users.AsNoTracking().SingleAsync(x=>x.Id==f.ReviewerId);
            var session=await db.UserSessions.AsNoTracking().SingleAsync(x=>x.UserId==f.ReviewerId);
            expires=session.ExpiresUtc;
            var passwordVersion=Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user.PasswordHash)));
            principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{
                new Claim(ClaimTypes.NameIdentifier,user.Id.ToString("D")),new Claim(ClaimTypes.Name,user.UserName),
                new Claim(ClaimTypes.Role,user.Role),new Claim("rac:session-id",session.Id.ToString("D")),
                new Claim("rac:password-version",passwordVersion)},RacAuthentication.Scheme));
        }
        using var scope=f.App.Services.CreateScope();
        var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        var store=new RacOrganizationTrainingAssessmentStore(factory,new ExpiringClock(now,expires.AddSeconds(1)));
        var plan=RacOrganizationTrainingPolicy.Create(Selected,"MARKET_DISCOVERY");
        var observations=new[]{new RacOrganizationTrainingPolicy.Observation(Module,new string('A',64),true,now.AddMinutes(-1),plan.PlanId)};
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.RecordForSessionAsync(principal,Selected,plan.PlanId,observations,default));
        await using var check=f.Context();Assert.Empty(await check.OrganizationTrainingAssessments.ToListAsync());
        var altered=new ClaimsIdentity(principal.Identity!);
        altered.RemoveClaim(altered.FindFirst("rac:password-version")!);
        altered.AddClaim(new Claim("rac:password-version",Convert.ToBase64String(new byte[32])));
        var current=new RacOrganizationTrainingAssessmentStore(factory,TimeProvider.System);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>current.RecordForSessionAsync(new ClaimsPrincipal(altered),
            Selected,plan.PlanId,observations,default));
        Assert.Empty(await check.OrganizationTrainingAssessments.ToListAsync());
        // The same fixture's real active session remains usable in actual clock;
        // the failed save was rolled back, not merely hidden from the response.
        var active=new RacOrganizationTrainingAssessmentStore(factory,TimeProvider.System);
        Assert.True((await active.RecordForSessionAsync(principal,Selected,plan.PlanId,observations,default)).Created);
        Assert.Single(await check.OrganizationTrainingAssessments.ToListAsync());
    }

    private const string GapPath="/api/admin/university/competency-gap";

    [Fact]
    public async Task Competency_gap_reports_current_scope_catalog_and_declarations_not_practical_evidence()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.RecordAsync("daniel","MARKET_DISCOVERY",41,(Module,true),(OtherModule,false));
        await fixture.RecordAsync("daniel","MARKET_DISCOVERY",42,(Module,false));
        await fixture.RecordAsync("gabriel","QUANTITATIVE_RESEARCH",43,(Module,true));
        using var client=await fixture.LoginAsync(RacRoles.Administrator);
        using var response=await client.GetAsync(GapPath+"?memberId=daniel");
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        Assert.Equal(new[]{"activationAuthorized","careerAuthorized","certificationAuthorized","declarationCount","declarationIntegrityVerified",
            "independentReviewVerified","memberId","modules","planId","planStatus","practiceVerified","role","status","tradingAuthorized"},
            root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        var plan=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY");
        Assert.Equal("daniel",root.GetProperty("memberId").GetString());
        Assert.Equal(plan.PlanId,root.GetProperty("planId").GetString());
        Assert.Equal("MARKET_DISCOVERY",root.GetProperty("role").GetString());
        Assert.Equal("AUTHENTICATED_COMPETENCY_EVIDENCE_REQUIRED",root.GetProperty("status").GetString());
        Assert.Equal(2,root.GetProperty("declarationCount").GetInt32());
        Assert.True(root.GetProperty("declarationIntegrityVerified").GetBoolean());
        foreach(var flag in new[]{"activationAuthorized","careerAuthorized","certificationAuthorized","independentReviewVerified","practiceVerified","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        var modules=root.GetProperty("modules").EnumerateArray().ToArray();
        Assert.Equal(plan.RequiredModules,modules.Select(m=>m.GetProperty("moduleId").GetString()).ToArray());
        foreach(var module in modules)
        {
            Assert.Equal("AUTHENTICATED_EVIDENCE_REQUIRED",module.GetProperty("status").GetString());
            Assert.Equal("RUBRIC_FLOOR_ONLY",module.GetProperty("catalogStatus").GetString());
            Assert.True(module.GetProperty("minimumCatalogCases").GetInt32()>0);
        }
        Assert.Equal(1,modules[0].GetProperty("declaredPassedCount").GetInt32());
        Assert.Equal(1,modules[0].GetProperty("declaredFailedCount").GetInt32());
        Assert.Equal(0,modules[1].GetProperty("declaredPassedCount").GetInt32());
        Assert.Equal(1,modules[1].GetProperty("declaredFailedCount").GetInt32());
        Assert.DoesNotContain(fixture.ReviewerId.ToString(),json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EvidenceSha256",json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("gabriel",json);
        await using var db=fixture.Context();
        Assert.Equal(3,await db.OrganizationTrainingAssessments.CountAsync());
        Assert.False(await db.TestnetOrders.AnyAsync());
    }

    [Fact]
    public async Task Competency_gap_denies_non_owner_and_noncanonical_targets()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var anonymous=fixture.Client();using var op=await fixture.LoginAsync(RacRoles.Operator);
        using var reviewer=await fixture.LoginAsync(RacRoles.RiskReviewer);using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var target=GapPath+"?memberId=daniel";
        await Expect(anonymous,target,HttpStatusCode.Unauthorized);
        await Expect(op,target,HttpStatusCode.Forbidden);
        await Expect(reviewer,target,HttpStatusCode.Forbidden);
        await Expect(owner,GapPath+"?memberId=unknown",HttpStatusCode.Forbidden);
        foreach(var invalid in new[]{GapPath+"?memberId=Daniel",target+"&memberId=gabriel",GapPath+"?memberId=%64aniel",target+"&scope=private"})
            await Expect(owner,invalid,HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Competency_gap_empty_v6_rubric_does_not_verify_practice()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using var response=await owner.GetAsync(GapPath+"?memberId=rafael");
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root=doc.RootElement;
        Assert.Equal(0,root.GetProperty("declarationCount").GetInt32());
        Assert.False(root.GetProperty("declarationIntegrityVerified").GetBoolean());
        foreach(var id in new[]{"ADVISORY_ONLY_CAPACITY","LEDGER_RECONCILIATION"})
        {
            var module=root.GetProperty("modules").EnumerateArray().Single(m=>m.GetProperty("moduleId").GetString()==id);
            Assert.Equal(4,module.GetProperty("minimumCatalogCases").GetInt32());
            Assert.Equal("RUBRIC_FLOOR_ONLY",module.GetProperty("catalogStatus").GetString());
            Assert.Equal("AUTHENTICATED_EVIDENCE_REQUIRED",module.GetProperty("status").GetString());
        }
        foreach(var flag in new[]{"practiceVerified","independentReviewVerified","certificationAuthorized","careerAuthorized","activationAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
    }

    [Fact]
    public async Task Competency_gap_absent_assessment_schema_returns_unavailable()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync(assessment:false);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,GapPath+"?memberId=daniel",HttpStatusCode.ServiceUnavailable);
    }

    private static string[] KnownSyntheticDigests(RacOrganizationTrainingPolicy.Plan plan)
    {
        var v1=RacOrganizationTrainingExercise.Run(plan);
        var v2=RacOrganizationTrainingExerciseV2.Run(plan);
        var v3=RacOrganizationTrainingExerciseV3.Run(plan);
        var v4=RacOrganizationTrainingExerciseV4.Run(plan);
        var v5=RacOrganizationTrainingExerciseV5.Run(plan);
        return new[]{v1.InputSha256,v1.ResultSha256,v1.EvidenceSha256,v2.InputSha256,v2.ResultSha256,v2.EvidenceSha256,
            v3.InputSha256,v3.ResultSha256,v3.EvidenceSha256,v4.InputSha256,v4.ResultSha256,v4.EvidenceSha256,
            v5.InputSha256,v5.ResultSha256,v5.EvidenceSha256};
    }

    [Fact]
    public async Task Intake_rejects_known_current_catalog_artifacts_without_partial_capture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();using var reviewer=await f.LoginAsync(RacRoles.RiskReviewer);
        var plan=RacOrganizationTrainingPolicy.Create(Selected,"MARKET_DISCOVERY");
        var known=KnownSyntheticDigests(plan);
        Assert.Equal(15,known.Length);
        // Both positive and negative declarations are not practice if the
        // evidence is an exact known deterministic artifact, regardless of module.
        foreach(var digest in known)
        {
            await Post(reviewer,Payload(digest:digest),HttpStatusCode.BadRequest);
            await Post(reviewer,Payload(module:OtherModule,passed:false,digest:digest),HttpStatusCode.BadRequest);
        }
        var observed=DateTimeOffset.UtcNow.AddMinutes(-1).UtcDateTime.ToString("O");
        var mixed=JsonSerializer.Serialize(new{memberId=Selected,planId=plan.PlanId,captureAcknowledged=true,
            observations=new[]{
                new{moduleId=Module,evidenceSha256=new string('B',64),passed=true,observedUtc=observed},
                new{moduleId=OtherModule,evidenceSha256=known[0],passed=false,observedUtc=observed}}});
        await Post(reviewer,mixed,HttpStatusCode.BadRequest);
        await using var db=f.Context();Assert.Empty(await db.OrganizationTrainingAssessments.ToListAsync());
        Assert.Empty(await db.AgentCredentials.ToListAsync());Assert.Empty(await db.AgentTasks.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Intake_known_digest_guard_preserves_legacy_rows_and_unverified_other_digests()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();using var reviewer=await f.LoginAsync(RacRoles.RiskReviewer);
        using var owner=await f.LoginAsync(RacRoles.Administrator);
        var plan=RacOrganizationTrainingPolicy.Create(Selected,"MARKET_DISCOVERY");
        var known=KnownSyntheticDigests(plan);
        var recorded=DateTimeOffset.UtcNow.AddMinutes(-1);
        var observed=recorded.AddSeconds(-10);
        var observation=new RacOrganizationTrainingPolicy.Observation(Module,known[0],true,observed,plan.PlanId);
        var legacy=RacOrganizationTrainingDeclarationIntegrity.Create(plan,f.ReviewerId,[observation],recorded);
        await using(var db=f.Context())
        {
            db.OrganizationTrainingAssessments.Add(new RacOrganizationTrainingAssessmentRecord{
                AssessmentSha256=legacy.AssessmentSha256,MemberId=Selected,PlanId=plan.PlanId,SubmittedById=f.ReviewerId,
                AssessmentStatus=legacy.AssessmentStatus,VerificationStatus="DECLARED_UNVERIFIED",
                EvidenceJson=legacy.EvidenceJson,RecordedUtc=recorded});
            await db.SaveChangesAsync();
        }
        await AssertReport(owner,f,Selected,"MARKET_DISCOVERY",Module,1,1,1,0,"DECLARED_PASSED_ONLY",true);
        var body=Payload(digest:new string('B',64),passed:false);
        var receipt=Receipt(await Post(reviewer,body,HttpStatusCode.OK),"RETRAINING_REQUIRED");
        Assert.True(receipt.Created);
        var replay=Receipt(await Post(reviewer,body,HttpStatusCode.OK),"RETRAINING_REQUIRED");
        Assert.False(replay.Created);Assert.Equal(receipt.Hash,replay.Hash);
        // No retroactive rewrite or evidence promotion, but a new authenticated
        // submission of the known synthetic reference is rejected even as a retry.
        await Post(reviewer,Payload(digest:known[0],observed:observed.UtcDateTime.ToString("O")),HttpStatusCode.BadRequest);
        await AssertReport(owner,f,Selected,"MARKET_DISCOVERY",Module,2,2,1,1,"MIXED_DECLARATIONS",true);
        await using var check=f.Context();
        var rows=await check.OrganizationTrainingAssessments.AsNoTracking().ToArrayAsync();
        Assert.Equal(2,rows.Length);
        var preserved=rows.Single(x=>x.AssessmentSha256==legacy.AssessmentSha256);
        Assert.Equal(legacy.EvidenceJson,preserved.EvidenceJson);
        Assert.Equal(recorded,preserved.RecordedUtc);
        Assert.All(rows,x=>Assert.Equal("DECLARED_UNVERIFIED",x.VerificationStatus));
        Assert.Empty(await check.TestnetOrders.ToListAsync());
    }
}
