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

public sealed class RacUniversitySyntheticLabHttpTests
{
    private const string Path="/api/admin/university/synthetic-lab";
    private const string Request=Path+"?memberId=daniel";
    private const string Registry="20261202004816_OrganizationRegistry";
    private const string SessionMigration="20261222184309_OrganizationTrainingAssessmentAudit";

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
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_UNIVERSITY_LAB_TEST_"+Guid.NewGuid().ToString("N"),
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


    private static void Exact(JsonElement data,params string[] keys)
        =>Assert.Equal(keys.OrderBy(x=>x,StringComparer.Ordinal),data.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
    private static async Task<string> AssertReport(HttpClient owner,string id,string role)
    {
        using var response=await owner.GetAsync(Path+"?memberId="+id);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();Assert.True(System.Text.Encoding.UTF8.GetByteCount(json)<8192);
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Exact(root,"memberId","planId","planStatus","version","mode","modules","simulationSha256","agentExecutionVerified",
            "trainingApproved","certificationAuthorized","activationAuthorized","tradingAuthorized");
        var plan=RacOrganizationTrainingPolicy.Create(id,role);var expected=RacOrganizationTrainingExerciseV2.Run(plan);
        Assert.Equal(id,root.GetProperty("memberId").GetString());Assert.Equal(plan.PlanId,root.GetProperty("planId").GetString());
        Assert.Equal(plan.Status,root.GetProperty("planStatus").GetString());Assert.Equal(expected.Version,root.GetProperty("version").GetString());
        Assert.Equal("EXERCISE_SIMULATION_ONLY",root.GetProperty("mode").GetString());
        Assert.Equal(expected.EvidenceSha256,root.GetProperty("simulationSha256").GetString());
        foreach(var flag in new[]{"agentExecutionVerified","trainingApproved","certificationAuthorized","activationAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        var modules=root.GetProperty("modules");Assert.Equal(expected.Modules.Count,modules.GetArrayLength());
        for(int i=0;i<modules.GetArrayLength();i++)
        {
            var m=modules[i];var e=expected.Modules[i];Exact(m,"moduleId","status","cases");
            Assert.Equal(e.ModuleId,m.GetProperty("moduleId").GetString());Assert.Equal(e.Status,m.GetProperty("status").GetString());
            var cases=m.GetProperty("cases");Assert.Equal(e.Cases.Count,cases.GetArrayLength());
            for(int j=0;j<cases.GetArrayLength();j++)
            {
                var c=cases[j];var ec=e.Cases[j];Exact(c,"caseId","expected","observed","matchesExpected");
                Assert.Equal(ec.Id,c.GetProperty("caseId").GetString());Assert.Equal(ec.Expected,c.GetProperty("expected").GetString());
                Assert.Equal(ec.Observed,c.GetProperty("observed").GetString());Assert.Equal(ec.MatchesExpected,c.GetProperty("matchesExpected").GetBoolean());
            }
        }
        foreach(var hidden in new[]{"InputJson","InputSha256","EvidenceJson","PasswordHash","SessionId","SubmittedById","synthetic-private-label",
            "FIXTUREUSDT","FIXTURE_EXCHANGE","BTCUSDT","fake-exercise-agent","rebeca","gabriel","carlos","ana"})
            if(hidden!=id)Assert.DoesNotContain(hidden,json,StringComparison.OrdinalIgnoreCase);
        return json;
    }
    private static async Task NoWrites(Fixture fixture,int members=21,int lifecycle=21)
    {
        await using var db=fixture.Context();Assert.Equal(members,await db.OrganizationMembers.CountAsync());
        Assert.Equal(lifecycle,await db.OrganizationLifecycle.CountAsync());Assert.Empty(await db.OrganizationTrainingAssessments.ToListAsync());
        Assert.Empty(await db.OrganizationLeadershipDemandEvidence.ToListAsync());Assert.Empty(await db.AgentTasks.ToListAsync());
        Assert.Empty(await db.AgentCredentials.ToListAsync());Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Owner_only_executes_current_synthetic_policy_cases_without_attribution_or_writes()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anon=fixture.Client())await Expect(anon,Request,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Request,HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Request,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var a=await AssertReport(owner,"daniel","MARKET_DISCOVERY");Assert.Equal(a,await AssertReport(owner,"daniel","MARKET_DISCOVERY"));
        Assert.NotEqual(a,await AssertReport(owner,"lucas","EXCHANGE_HEALTH"));
        await AssertReport(owner,"rebeca","RESEARCH");await NoWrites(fixture);
    }

    [Fact]
    public async Task Unhomologated_plan_stays_empty_and_only_current_registry_role_is_used()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            db.OrganizationMembers.Add(new RacOrganizationMember{Id="virtual-lab-fixture",Name="synthetic-private-label",Role="LEAD_QUANTITATIVE",
                ReportsTo="rebeca",State="PENDING_HOMOLOGATION",CreatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        var before=await AssertReport(owner,"virtual-lab-fixture","LEAD_QUANTITATIVE");
        await using(var db=fixture.Context())
        {
            var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="virtual-lab-fixture");member.Role="AUDIT";await db.SaveChangesAsync();
        }
        Assert.NotEqual(before,await AssertReport(owner,"virtual-lab-fixture","AUDIT"));
        await Expect(owner,Path+"?memberId=virtual-unknown",HttpStatusCode.Forbidden);await NoWrites(fixture,22,21);
    }

    [Fact]
    public async Task Literal_canonical_query_and_current_plan_required()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var invalid in new[]{Path,Path+"?memberId=",Path+"?memberId=Daniel",Path+"?MemberId=daniel",Path+"?memberId=%64aniel",
            Request+"&memberId=lucas",Request+"&moduleId=PUBLIC_DATA_INTEGRITY",Request+"&planId=old",Request+"&role=RISK",
            Request+"&input=private",Path+"?memberId="+new string('a',81),Path.Replace("/api","/API")+"?memberId=daniel"})
            await Expect(owner,invalid,HttpStatusCode.BadRequest);
        using(var request=new HttpRequestMessage(HttpMethod.Get,Request){Content=new StringContent("{}")})
        using(var response=await owner.SendAsync(request))
        {Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);}
        using(var response=await owner.PostAsJsonAsync(Request,new{start=true}))
            Assert.Contains(response.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed,HttpStatusCode.Forbidden});
        await Expect(owner,Request,HttpStatusCode.OK);
        using var curriculum=await owner.GetAsync("/api/admin/university/curriculum?memberId=daniel");
        Assert.Equal(HttpStatusCode.OK,curriculum.StatusCode);await NoWrites(fixture);
    }

    [Fact]
    public async Task Missing_schema_and_inconsistent_founder_fail_closed_without_report()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="daniel");member.Role="EXCHANGE_HEALTH";await db.SaveChangesAsync();
        }
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [__EFMigrationsHistory] WHERE MigrationId={Registry}");
        }
        await Expect(owner,Path+"?memberId=lucas",HttpStatusCode.ServiceUnavailable);
        await NoWrites(fixture);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.UserSessions");
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Revoked_expired_or_downgraded_owner_denied()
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
            {var session=await db.UserSessions.SingleAsync(x=>x.UserId==fixture.OwnerId);session.ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(-5);await db.SaveChangesAsync();}
            await Expect(owner,Request,HttpStatusCode.Unauthorized);
        }
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await using(var db=fixture.Context())
            {var user=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);user.Role=RacRoles.Operator;await db.SaveChangesAsync();}
            await Expect(owner,Request,HttpStatusCode.Unauthorized);
        }
        await NoWrites(fixture);
    }

    private const string CatalogPath="/api/admin/university/synthetic-lab-catalog";
    private static string Catalog(string member,int version)=>CatalogPath+"?memberId="+member+"&version="+version;

    private static async Task<string> AssertCatalog(HttpClient client,string member,string role,int version,int activeModules)
    {
        using var response=await client.GetAsync(Catalog(member,version));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(json),1,8192);
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Exact(root,"memberId","planId","planStatus","version","mode","modules","simulationSha256","agentExecutionVerified",
            "trainingApproved","certificationAuthorized","activationAuthorized","tradingAuthorized");
        var plan=RacOrganizationTrainingPolicy.Create(member,role);
        var expected=version switch{3=>V3(plan),4=>V4(plan),5=>V5(plan),6=>V6(plan),_=>throw new ArgumentException()};
        Assert.Equal(member,root.GetProperty("memberId").GetString());
        Assert.Equal(plan.PlanId,root.GetProperty("planId").GetString());
        Assert.Equal(plan.Status,root.GetProperty("planStatus").GetString());
        Assert.Equal("RAC_TRAINING_EXERCISE_V"+version,root.GetProperty("version").GetString());
        Assert.Equal("EXERCISE_SIMULATION_ONLY",root.GetProperty("mode").GetString());
        Assert.Equal(expected.Hash,root.GetProperty("simulationSha256").GetString());
        foreach(var flag in new[]{"agentExecutionVerified","trainingApproved","certificationAuthorized","activationAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        var modules=root.GetProperty("modules");
        Assert.Equal(expected.Modules.Count,modules.GetArrayLength());
        Assert.Equal(activeModules,modules.EnumerateArray().Count(m=>m.GetProperty("cases").GetArrayLength()>0));
        for(int i=0;i<modules.GetArrayLength();i++)
        {
            var m=modules[i];var e=expected.Modules[i];Exact(m,"moduleId","status","cases");
            Assert.Equal(e.ModuleId,m.GetProperty("moduleId").GetString());
            Assert.Equal(e.Status,m.GetProperty("status").GetString());
            var cases=m.GetProperty("cases");Assert.Equal(e.Cases.Count,cases.GetArrayLength());
            for(int j=0;j<cases.GetArrayLength();j++)
            {
                var c=cases[j];var ec=e.Cases[j];Exact(c,"caseId","expected","observed","matchesExpected");
                Assert.Equal(ec.Id,c.GetProperty("caseId").GetString());
                Assert.Equal(ec.Expected,c.GetProperty("expected").GetString());
                Assert.Equal(ec.Observed,c.GetProperty("observed").GetString());
                Assert.Equal(ec.MatchesExpected,c.GetProperty("matchesExpected").GetBoolean());
            }
        }
        foreach(var hidden in new[]{"InputJson","InputSha256","ResultSha256","fixture-reviewer","fixture-diagnostic",
            "synthetic-private-label","42000000-0000","SessionId","PasswordHash"})
            Assert.DoesNotContain(hidden,json,StringComparison.OrdinalIgnoreCase);
        return json;
        static (string Hash,IReadOnlyList<RacOrganizationTrainingExercise.Module> Modules) V3(RacOrganizationTrainingPolicy.Plan p)
        {var r=RacOrganizationTrainingExerciseV3.Run(p);return(r.EvidenceSha256,r.Modules);}
        static (string Hash,IReadOnlyList<RacOrganizationTrainingExercise.Module> Modules) V4(RacOrganizationTrainingPolicy.Plan p)
        {var r=RacOrganizationTrainingExerciseV4.Run(p);return(r.EvidenceSha256,r.Modules);}
        static (string Hash,IReadOnlyList<RacOrganizationTrainingExercise.Module> Modules) V5(RacOrganizationTrainingPolicy.Plan p)
        {var r=RacOrganizationTrainingExerciseV5.Run(p);return(r.EvidenceSha256,r.Modules);}
        static (string Hash,IReadOnlyList<RacOrganizationTrainingExercise.Module> Modules) V6(RacOrganizationTrainingPolicy.Plan p)
        {var r=RacOrganizationTrainingExerciseV6.Run(p);return(r.EvidenceSha256,r.Modules);}
    }

    [Fact]
    public async Task Versioned_catalog_uses_only_selected_catalog_and_current_plan()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var scientific=await AssertCatalog(owner,"rebeca","RESEARCH",3,2);
        Assert.Equal(scientific,await AssertCatalog(owner,"rebeca","RESEARCH",3,2));
        await AssertCatalog(owner,"gabriel","QUANTITATIVE_RESEARCH",3,2);
        await AssertCatalog(owner,"rebeca","RESEARCH",4,0);
        await AssertCatalog(owner,"miguel","AUDIT",4,2);
        await AssertCatalog(owner,"ana","COORDINATION",4,2);
        await AssertCatalog(owner,"miguel","AUDIT",3,0);
        await AssertReport(owner,"daniel","MARKET_DISCOVERY");
        await NoWrites(fixture);
    }

    [Fact]
    public async Task Versioned_catalog_rejects_noncanonical_version_inputs_and_write_method()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var target in new[]{CatalogPath,CatalogPath+"?memberId=rebeca",Catalog("rebeca",1),Catalog("rebeca",2),
            Catalog("rebeca",7),Catalog("rebeca",3)+"&version=4",Catalog("rebeca",3)+"&planId=old",
            CatalogPath+"?version=3&memberId=rebeca",CatalogPath+"?memberId=rebeca&version=%33",
            CatalogPath+"?memberId=rebeca&version=03",CatalogPath+"?memberId=Rebeca&version=3",
            CatalogPath+"?memberId=rebeca&Version=3",Catalog("rebeca",3)+"&input=fixture",
            CatalogPath+"?memberId=rebeca&version=3&memberId=ana"})
            await Expect(owner,target,HttpStatusCode.BadRequest);
        using(var request=new HttpRequestMessage(HttpMethod.Get,Catalog("rebeca",3)){Content=new StringContent("{}")})
        using(var response=await owner.SendAsync(request))
        {Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);}
        using(var response=await owner.PostAsJsonAsync(Catalog("rebeca",3),new{start=true}))
            Assert.Contains(response.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed,HttpStatusCode.Forbidden});
        await Expect(owner,Catalog("unknown-fixture",4),HttpStatusCode.Forbidden);await NoWrites(fixture);
    }

    [Fact]
    public async Task Versioned_catalog_owner_session_and_registry_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anon=fixture.Client())await Expect(anon,Catalog("rebeca",3),HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Catalog("ana",4),HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Catalog("ana",4),HttpStatusCode.Forbidden);
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await Expect(owner,Catalog("ana",4),HttpStatusCode.OK);
            await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
            await Expect(owner,Catalog("ana",4),HttpStatusCode.Unauthorized);
        }
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await using(var db=fixture.Context())
            {var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="rebeca");member.Role="AUDIT";await db.SaveChangesAsync();}
            await Expect(owner,Catalog("rebeca",3),HttpStatusCode.ServiceUnavailable);
            await using(var db=fixture.Context())
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [__EFMigrationsHistory] WHERE MigrationId={Registry}");
            await Expect(owner,Catalog("ana",4),HttpStatusCode.ServiceUnavailable);
        }
        await NoWrites(fixture);
    }

    [Fact]
    public async Task V5_catalog_owner_diagnostic_guards_without_trade_records_or_values()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anon=fixture.Client())await Expect(anon,Catalog("carlos",5),HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Catalog("market-btc",5),HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var a=await AssertCatalog(owner,"carlos","RISK",5,2);
        Assert.Equal(a,await AssertCatalog(owner,"carlos","RISK",5,2));
        var paper=await AssertCatalog(owner,"market-btc","PAPER_TRADING",5,2);
        foreach(var hidden in new[]{"GrossPnlBrl","RealizedNetPnlBrl","FillCount","PositionCount","PriceBrl","Quantity","TradeId"})
            Assert.DoesNotContain(hidden,paper,StringComparison.OrdinalIgnoreCase);
        await AssertCatalog(owner,"rebeca","RESEARCH",5,0);
        await Expect(owner,Catalog("market-btc",5)+"&version=4",HttpStatusCode.BadRequest);
        await Expect(owner,Catalog("unknown-fixture",5),HttpStatusCode.Forbidden);
        await NoWrites(fixture);
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Expect(owner,Catalog("carlos",5),HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task V6_catalog_owner_only_capital_liquidity_no_practice_or_financial_values()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anon=fixture.Client())await Expect(anon,Catalog("rafael",6),HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Catalog("samuel",6),HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Catalog("rafael",6),HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var a=await AssertCatalog(owner,"rafael","CAPITAL_ANALYSIS",6,2);
        Assert.Equal(a,await AssertCatalog(owner,"rafael","CAPITAL_ANALYSIS",6,2));
        var b=await AssertCatalog(owner,"samuel","LIQUIDITY_COST_ANALYSIS",6,2);
        Assert.NotEqual(a,b);
        foreach(var hidden in new[]{"BTCUSDT","SYNTHETIC_V6","Cash","PriceBrl","Quantity","FeeBrl","RealizedNetPnlBrl",
            "GrossPnlBrl","ResearchReinvestmentCeiling","Bids","Asks","ExecutedUtc","InputJson"})
        {
            Assert.DoesNotContain("\""+hidden+"\"",a,StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\""+hidden+"\"",b,StringComparison.OrdinalIgnoreCase);
        }
        await AssertCatalog(owner,"rafael","CAPITAL_ANALYSIS",5,0);
        await AssertCatalog(owner,"carlos","RISK",6,0);
        foreach(var invalid in new[]{Catalog("rafael",7),Catalog("rafael",6)+"&version=5",
            Catalog("rafael",6)+"&input=fixture",CatalogPath+"?memberId=rafael&version=06",
            CatalogPath+"?memberId=rafael&version=%36",CatalogPath+"?version=6&memberId=rafael"})
            await Expect(owner,invalid,HttpStatusCode.BadRequest);
        await Expect(owner,Catalog("unknown-fixture",6),HttpStatusCode.Forbidden);
        using(var response=await owner.PostAsJsonAsync(Catalog("rafael",6),new{start=true}))
            Assert.Contains(response.StatusCode,new[]{HttpStatusCode.NotFound,HttpStatusCode.MethodNotAllowed,HttpStatusCode.Forbidden});
        await NoWrites(fixture);
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Expect(owner,Catalog("rafael",6),HttpStatusCode.Unauthorized);
    }
}
