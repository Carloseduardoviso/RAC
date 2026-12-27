using System.Data.Common;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationTransferPreviewHttpTests
{
    private const string Path="/api/admin/organization/transfer-preview";
    private const string Request=Path+"?memberId=daniel&expectedSupervisorId=rebeca&supervisorId=fixture-research";
    private const string Registry="20261202004816_OrganizationRegistry";
    private const string SessionMigration="20261222132256_RacUserSessions";

    private sealed class ExpireDuringRegistryRead:DbCommandInterceptor
    {
        public bool Armed;
        public bool Hit;
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken cancellationToken=default)
        {
            if(Armed&&command.CommandText.Contains("[OrganizationMembers]",StringComparison.Ordinal))
            {
                Armed=false;Hit=true;
                // Fixture only: let the persisted session expiry elapse after
                // normal auth but before final snapshot publication.
                await Task.Delay(TimeSpan.FromSeconds(5),cancellationToken);
            }
            return result;
        }
    }

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,Guid ownerId)
        {this.options=options;App=app;OwnerId=ownerId;}
        public RacDbContext Context()=>new(options);

        public static async Task<Fixture> CreateAsync(ExpireDuringRegistryRead? expiry=null)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_ORG_TRANSFER_HTTP_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>{o.UseSqlServer(cs);if(expiry is not null)o.AddInterceptors(expiry);});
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

    private static string Query(string member,string expected,string supervisor) =>
        Path+"?memberId="+member+"&expectedSupervisorId="+expected+"&supervisorId="+supervisor;

    private static async Task AddFixtureMembers(Fixture fixture)
    {
        await using var db=fixture.Context();
        RacOrganizationMember Member(string id,string supervisor,string state="REGISTERED")=>new()
        {Id=id,Name="PRIVATE_FIXTURE_LABEL",Role="AUDIT",ReportsTo=supervisor,State=state,CreatedUtc=DateTimeOffset.UtcNow};
        db.OrganizationMembers.AddRange(Member("fixture-research","rebeca"),Member("fixture-child","daniel"),
            Member("fixture-pending","rebeca","PENDING_HOMOLOGATION"),Member("fixture-paper","ana"));
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> Report(HttpClient owner,string request,string status)
    {
        using var response=await owner.GetAsync(request);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        var raw=await response.Content.ReadAsStringAsync();using var document=JsonDocument.Parse(raw);var row=document.RootElement;
        Assert.Equal(new[]{"activationAuthorized","currentSupervisorId","directReports","evidenceSha256","independentReviewVerified",
            "memberId","openPositions","pendingTasks","permissionChangeAuthorized","proposedSupervisorId","status","tradingAuthorized","transferAuthorized"},
            row.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal(status,row.GetProperty("status").GetString());
        Assert.Matches("^[A-F0-9]{64}$",row.GetProperty("evidenceSha256").GetString()!);
        foreach(var flag in new[]{"activationAuthorized","independentReviewVerified","permissionChangeAuthorized","tradingAuthorized","transferAuthorized"})
            Assert.False(row.GetProperty(flag).GetBoolean());
        foreach(var hidden in new[]{"PRIVATE_FIXTURE_LABEL","PRIVATE_TASK","passwordHash","messages","credential","role","version"})
            Assert.DoesNotContain(hidden,raw,StringComparison.OrdinalIgnoreCase);
        return row.Clone();
    }

    [Fact]
    public async Task Owner_preview_reuses_current_hierarchy_and_never_changes_state_or_permissions()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await AddFixtureMembers(fixture);
        using(var anon=fixture.Client())await Expect(anon,Request,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Request,HttpStatusCode.Forbidden);
        using(var reviewer=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(reviewer,Request,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var row=await Report(owner,Request,"DIRECT_REPORTS_REVIEW_REQUIRED");
        Assert.Equal("daniel",row.GetProperty("memberId").GetString());
        Assert.Equal("rebeca",row.GetProperty("currentSupervisorId").GetString());
        Assert.Equal("fixture-research",row.GetProperty("proposedSupervisorId").GetString());
        Assert.Equal(1,row.GetProperty("directReports").GetInt32());
        Assert.Equal(0,row.GetProperty("pendingTasks").GetInt32());
        Assert.Equal(0,row.GetProperty("openPositions").GetInt32());
        var again=await Report(owner,Request,"DIRECT_REPORTS_REVIEW_REQUIRED");
        Assert.Equal(row.GetProperty("evidenceSha256").GetString(),again.GetProperty("evidenceSha256").GetString());
        // A leaf in the same founding reporting scope can be structurally previewed,
        // but this does not establish the proposed supervisor's authority.
        await Report(owner,Query("gabriel","rebeca","fixture-research"),"STRUCTURAL_PREVIEW_REVIEW_REQUIRED");
        await using var db=fixture.Context();
        Assert.Equal("rebeca",(await db.OrganizationMembers.SingleAsync(x=>x.Id=="daniel")).ReportsTo);
        Assert.Equal("rebeca",(await db.OrganizationMembers.SingleAsync(x=>x.Id=="gabriel")).ReportsTo);
        Assert.Equal("daniel",(await db.OrganizationMembers.SingleAsync(x=>x.Id=="fixture-child")).ReportsTo);
        Assert.Equal(21,await db.OrganizationLifecycle.CountAsync());
        Assert.False(await db.AgentCredentials.AnyAsync());Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
    }

    [Fact]
    public async Task Invalid_scope_cycle_founder_and_stale_expected_supervisor_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await AddFixtureMembers(fixture);using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Report(owner,Query("carlos","ana","rebeca"),"ESSENTIAL_REVIEW_REQUIRED");
        await Report(owner,Query("daniel","rebeca","daniel"),"INVALID_TRANSFER_GRAPH");
        await Report(owner,Query("daniel","rebeca","fixture-child"),"INVALID_TRANSFER_GRAPH");
        await Report(owner,Query("daniel","rebeca","carlos"),"FOUNDING_SCOPE_MISMATCH");
        await Report(owner,Query("daniel","rebeca","fixture-pending"),"SUPERVISOR_STATE_NOT_ELIGIBLE");
        await Report(owner,Query("daniel","rebeca","rebeca"),"NO_CHANGE");
        await Expect(owner,Query("daniel","ana","fixture-research"),HttpStatusCode.Conflict);
        await Expect(owner,Query("unknown","rebeca","fixture-research"),HttpStatusCode.Forbidden);
        await using(var db=fixture.Context())await db.OrganizationMembers.Where(x=>x.Id=="gabriel").ExecuteUpdateAsync(s=>s.SetProperty(x=>x.ReportsTo,"fixture-research"));
        // Existing graph changed in the fixture after the caller read the old edge.
        await Expect(owner,Query("gabriel","rebeca","ana"),HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Tasks_and_unknown_or_open_paper_positions_block_transfer_without_order_effects()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await AddFixtureMembers(fixture);using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var before=await Report(owner,Query("gabriel","rebeca","fixture-research"),"STRUCTURAL_PREVIEW_REVIEW_REQUIRED");
        await using(var db=fixture.Context())
        {
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="gabriel",Description="PRIVATE_TASK",Status="Running",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        var blocked=await Report(owner,Query("gabriel","rebeca","fixture-research"),"DRAIN_REQUIRED");
        Assert.Equal(1,blocked.GetProperty("pendingTasks").GetInt32());
        Assert.NotEqual(before.GetProperty("evidenceSha256").GetString(),blocked.GetProperty("evidenceSha256").GetString());
        var paperQuery=Query("market-btc","ana","fixture-paper");
        var unknown=await Report(owner,paperQuery,"EVIDENCE_REQUIRED");
        Assert.Equal(JsonValueKind.Null,unknown.GetProperty("openPositions").ValueKind);
        await using(var db=fixture.Context())
        {
            db.PaperAccounts.Add(new PaperAccount{Id=1,Running=false});
            db.PaperPositions.Add(new PaperPosition{Symbol="BTCUSDT",Quantity=1m,EntryPriceBrl=10m,LastPriceBrl=10m});
            await db.SaveChangesAsync();
        }
        var open=await Report(owner,paperQuery,"OPEN_POSITIONS");
        Assert.Equal(1,open.GetProperty("openPositions").GetInt32());
        await using var check=fixture.Context();
        Assert.Equal(1,await check.PaperPositions.CountAsync());Assert.False(await check.Orders.AnyAsync());Assert.False(await check.TestnetOrders.AnyAsync());
        Assert.Equal("ana",(await check.OrganizationMembers.SingleAsync(x=>x.Id=="market-btc")).ReportsTo);
    }

    [Fact]
    public async Task Canonical_request_and_session_schema_fences()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await AddFixtureMembers(fixture);using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        foreach(var target in new[]{Path,Request.Replace("daniel","Daniel"),Request.Replace("daniel","%64aniel"),
            Request.Replace("expectedSupervisorId","ExpectedSupervisorId"),Request+"&scope=private",Request+"&memberId=daniel",
            Request.Replace("/api","/API"),Query("daniel","rebeca",new string('a',81))})
            await Expect(owner,target,HttpStatusCode.BadRequest);
        using(var req=new HttpRequestMessage(HttpMethod.Get,Request){Content=new StringContent("{}")})
        using(var reply=await owner.SendAsync(req))Assert.Equal(HttpStatusCode.BadRequest,reply.StatusCode);
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Expect(owner,Request,HttpStatusCode.Unauthorized);
        using var newOwner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [__EFMigrationsHistory] WHERE MigrationId={Registry}");
        await Expect(newOwner,Request,HttpStatusCode.ServiceUnavailable);
    }
    [Fact]
    public async Task Session_expiring_during_snapshot_read_cannot_publish_preview()
    {
        if(!OperatingSystem.IsWindows())return;
        var interceptor=new ExpireDuringRegistryRead();
        await using var fixture=await Fixture.CreateAsync(interceptor);await AddFixtureMembers(fixture);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            var session=await db.UserSessions.SingleAsync(x=>x.UserId==fixture.OwnerId);
            session.ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(4);await db.SaveChangesAsync();
        }
        interceptor.Armed=true;
        await Expect(owner,Request,HttpStatusCode.Forbidden);
        Assert.True(interceptor.Hit,"Expected the database read to occur before clock expiry.");
    }
}
