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

public sealed class RacUniversityFormationDemandHttpTests
{
    private const string Path="/api/admin/university/formation-demand";
    private const string Selected="daniel";
    private const string Module="SECURITY_AND_SCOPE";
    private const string OtherModule="RISK_AND_EMERGENCY_STOP";
    private const string AssessmentMigration="20261222184309_OrganizationTrainingAssessmentAudit";
    private const string Earlier="20261222182415_OrganizationDepartmentRegistry";
    private const string Request=Path+"?capacityPerSpecialist=1";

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
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_UNIVERSITY_DEMAND_TEST_"+Guid.NewGuid().ToString("N"),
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

        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();}
        }
    }

    private static async Task Expect(HttpClient client,string target,HttpStatusCode status)
    {
        var absolute=client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target;
        using var response=await client.GetAsync(new Uri(absolute,new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        Assert.Equal(status,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        if(status!=HttpStatusCode.OK)Assert.True(string.IsNullOrWhiteSpace(await response.Content.ReadAsStringAsync()));
    }

    private static RacAgentTaskRecord TaskRow(string status="Pending",string leader="rebeca",string specialist="daniel")
        =>new(){Id=Guid.NewGuid(),Leader=leader,Specialist=specialist,Description="PRIVATE_TEST_DESCRIPTION",Status=status,UpdatedUtc=DateTimeOffset.UtcNow};

    private static async Task AssertReport(HttpClient client,int unit,int expected)
    {
        using var response=await client.GetAsync(Path+"?capacityPerSpecialist="+unit);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        var json=await response.Content.ReadAsStringAsync();using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        Assert.Equal(new[]{"activationAuthorized","availabilityVerified","capacityPerSpecialist","certificationAuthorized","gaps","registrationAuthorized","status","tradingAuthorized","trainingAuthorized"},
            root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal(unit,root.GetProperty("capacityPerSpecialist").GetInt32());
        Assert.Equal("DECLARED_CAPACITY_ASSUMPTION",root.GetProperty("status").GetString());
        foreach(var flag in new[]{"activationAuthorized","availabilityVerified","certificationAuthorized","registrationAuthorized","tradingAuthorized","trainingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        var gaps=root.GetProperty("gaps");Assert.Equal(expected,gaps.GetArrayLength());
        if(expected==1)
        {
            var gap=gaps[0];Assert.Equal(new[]{"estimatedMissingAgents","pendingCandidates","pendingTasks","plannedCapacity","requiredModules","role"},
                gap.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
            Assert.Equal("MARKET_DISCOVERY",gap.GetProperty("role").GetString());
            Assert.Equal(2,gap.GetProperty("pendingTasks").GetInt64());
            Assert.Equal(1,gap.GetProperty("plannedCapacity").GetInt64());
            Assert.Equal(0,gap.GetProperty("pendingCandidates").GetInt64());
            Assert.Equal(1,gap.GetProperty("estimatedMissingAgents").GetInt64());
            Assert.Equal(RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY").RequiredModules,
                gap.GetProperty("requiredModules").EnumerateArray().Select(x=>x.GetString()).ToArray());
        }
        foreach(var hidden in new[]{"PRIVATE_TEST_DESCRIPTION","daniel","rebeca","planId","memberId","description","actor","candidateId"})
            Assert.DoesNotContain(hidden,json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Owner_only_aggregate_and_no_writes()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anon=fixture.Client())await Expect(anon,Request,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Request,HttpStatusCode.Forbidden);
        using(var risk=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(risk,Request,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await AssertReport(owner,1,0);
        await using(var db=fixture.Context())
        {db.AgentTasks.AddRange(TaskRow(),TaskRow("Running"),TaskRow("Completed"));await db.SaveChangesAsync();}
        await AssertReport(owner,1,1);await AssertReport(owner,2,0);await AssertReport(owner,1000,0);
        using(var scope=fixture.App.Services.CreateScope())
        {
            var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
            Assert.True(await new RacOrganizationProvisioningStore(factory).RegisterAsync("virtual-disc-1","Fixture candidate","MARKET_DISCOVERY",default));
        }
        await AssertReport(owner,1,0);
        await using var check=fixture.Context();
        Assert.Equal(3,await check.AgentTasks.CountAsync());Assert.Equal(22,await check.OrganizationMembers.CountAsync());
        Assert.Empty(await check.AgentCredentials.ToListAsync());Assert.Empty(await check.Orders.ToListAsync());Assert.Empty(await check.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Canonical_query_only_and_revocation()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var raw in new[]{Path,Path+"?capacityPerSpecialist=0",Path+"?capacityPerSpecialist=1001",
            Path+"?capacityPerSpecialist=01",Path+"?capacityPerSpecialist=%31",Request+"&capacityPerSpecialist=2",
            Request+"&memberId=daniel",Path.Replace("/api","/API")+"?capacityPerSpecialist=1"})
            await Expect(owner,raw,HttpStatusCode.BadRequest);
        using(var request=new HttpRequestMessage(HttpMethod.Get,Request){Content=new StringContent("{}")})
        using(var response=await owner.SendAsync(request))
        {Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);}
        await Expect(owner,Request,HttpStatusCode.OK);
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Expect(owner,Request,HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("carlos","daniel")]
    [InlineData("rebeca","Daniel")]
    [InlineData("rebeca","missing")]
    public async Task Inconsistent_route_fails_closed(string leader,string specialist)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {db.AgentTasks.AddRange(TaskRow(),TaskRow("Running",leader,specialist));await db.SaveChangesAsync();}
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Queue_bound_and_sql_failure_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            await db.Database.ExecuteSqlRawAsync("INSERT INTO rac.AgentTasks (Id,Leader,Specialist,Description,Status,Attempts,UpdatedUtc) SELECT TOP (10001) NEWID(),'rebeca','daniel','fixture','Pending',0,SYSUTCDATETIME() FROM sys.all_objects a CROSS JOIN sys.all_objects b");
            Assert.Equal(10001,await db.AgentTasks.CountAsync());
        }
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.AgentTasks");
        await Expect(owner,Request,HttpStatusCode.ServiceUnavailable);
    }
}