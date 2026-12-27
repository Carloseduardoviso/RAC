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

public sealed class RacOrganizationTransferRehearsalSqlTests
{
    private const string Path="/api/admin/organization/transfer-preview";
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
        public IDbContextFactory<RacDbContext> Factory()=>new FactoryAdapter(options);
        public IDbContextFactory<RacDbContext> FaultFactory()=>new FactoryAdapter(new DbContextOptionsBuilder<RacDbContext>(options).AddInterceptors(new FailAfterSave()).Options);

        public static async Task<Fixture> CreateAsync()
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_ORG_TRANSFER_REHEARSAL_"+Guid.NewGuid().ToString("N"),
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

    private sealed class FactoryAdapter(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class FailAfterSave:SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,int result,
            CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Synthetic failure after save before commit.");
    }
    private const string Member="fixture-transfer-member";
    private const string Before="fixture-transfer-before";
    private const string After="fixture-transfer-after";
    private const string Other="fixture-transfer-other";
    private static async Task Seed(Fixture f)
    {
        await using var db=f.Context();
        RacOrganizationMember Row(string id,string parent)=>new(){Id=id,Name="Fixture only",Role="AUDIT",
            ReportsTo=parent,State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
        db.OrganizationMembers.AddRange(Row(Before,"carlos"),Row(After,"carlos"),Row(Other,"carlos"),Row(Member,Before));
        db.PaperAccounts.Add(new PaperAccount{Id=1,Running=false});
        db.PaperPositions.Add(new PaperPosition{Symbol="BTCUSDT",Quantity=1m,EntryPriceBrl=10m,LastPriceBrl=10m});
        await db.SaveChangesAsync();
    }
    private static async Task<RacOrganizationTransferRehearsalStore.Request> Preview(HttpClient owner,string previous=Before,string proposed=After)
    {
        using var response=await owner.GetAsync(Path+"?memberId="+Member+"&expectedSupervisorId="+previous+"&supervisorId="+proposed);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("STRUCTURAL_PREVIEW_REVIEW_REQUIRED",body.RootElement.GetProperty("status").GetString());
        return new(Guid.NewGuid(),Member,previous,proposed,body.RootElement.GetProperty("evidenceSha256").GetString()!);
    }
    private static async Task<(RacOrganizationTransferRehearsalStore.Consent Owner,RacOrganizationTransferRehearsalStore.Consent Risk)> Consents(
        Fixture f,RacOrganizationTransferRehearsalStore.Request request)
    {
        await using var db=f.Context();
        var reviewer=await db.Users.SingleAsync(x=>x.Role==RacRoles.RiskReviewer);
        var ownerSession=await db.UserSessions.SingleAsync(x=>x.UserId==f.OwnerId);
        var riskSession=await db.UserSessions.SingleAsync(x=>x.UserId==reviewer.Id);
        var until=DateTimeOffset.UtcNow.AddMinutes(1);
        return (new(f.OwnerId,ownerSession.Id,request.OperationId,request.ExpectedPreviewSha256,until,true),
            new(reviewer.Id,riskSession.Id,request.OperationId,request.ExpectedPreviewSha256,until,true));
    }
    private static async Task AssertEdge(Fixture f,string expected,int audits)
    {
        await using var db=f.Context();var row=await db.OrganizationMembers.SingleAsync(x=>x.Id==Member);
        Assert.Equal(expected,row.ReportsTo);Assert.Equal("REGISTERED",row.State);Assert.Equal("AUDIT",row.Role);Assert.Null(row.Asset);
        Assert.Equal(audits,await db.OrganizationLifecycle.CountAsync(x=>x.MemberId==Member));
        Assert.Equal(21,await db.OrganizationLifecycle.CountAsync(x=>x.Reason=="INITIAL_REGISTRY"));
        Assert.False(await db.AgentCredentials.AnyAsync());Assert.False(await db.AgentTasks.AnyAsync());
        Assert.False(await db.OrganizationComputeReservations.AnyAsync());Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
        Assert.Equal(1,await db.PaperPositions.CountAsync());Assert.Equal(1m,(await db.PaperPositions.SingleAsync()).Quantity);
        Assert.False((await db.PaperAccounts.SingleAsync()).Running);
    }
    private static async Task AssertActivity(HttpClient owner,string expected)
    {
        using var response=await owner.GetAsync("/api/admin/agents/activity");
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var row=Assert.Single(json.RootElement.GetProperty("agents").EnumerateArray(),x=>x.GetProperty("id").GetString()==Member);
        Assert.Equal(expected,row.GetProperty("reportsTo").GetString());
        Assert.Equal("REGISTERED",row.GetProperty("state").GetString());
        Assert.False(json.RootElement.GetProperty("tradingAuthorized").GetBoolean());
    }

    [Fact]
    public async Task Actual_fixture_transfer_replay_and_explicit_reverse_refresh_activity_without_authority()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();await Seed(f);
        using var owner=await f.LoginAsync(RacRoles.Administrator);using var risk=await f.LoginAsync(RacRoles.RiskReviewer);
        var request=await Preview(owner);var consent=await Consents(f,request);
        var store=new RacOrganizationTransferRehearsalStore(f.Factory());
        var first=await store.ApplyAsync(request,consent.Owner,consent.Risk,default);
        Assert.True(first.Applied);Assert.False(first.Replayed);Assert.False(first.OperationallyAuthorized);Assert.False(first.TradingAuthorized);
        await AssertEdge(f,After,1);await AssertActivity(owner,After);
        var replay=await new RacOrganizationTransferRehearsalStore(f.Factory()).ApplyAsync(request,consent.Owner,consent.Risk,default);
        Assert.False(replay.Applied);Assert.True(replay.Replayed);await AssertEdge(f,After,1);
        var conflicting=(await Preview(owner,After,Other)) with {OperationId=request.OperationId};
        var conflictingConsents=await Consents(f,conflicting);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ApplyAsync(conflicting,conflictingConsents.Owner,conflictingConsents.Risk,default));
        await using(var db=f.Context())
        {
            var error=await Assert.ThrowsAsync<SqlException>(()=>db.OrganizationLifecycle.Where(x=>x.MemberId==Member).ExecuteDeleteAsync());
            Assert.Equal(51000,error.Number);
        }
        await AssertEdge(f,After,1);
        var reverse=await Preview(owner,After,Before);var reverseConsents=await Consents(f,reverse);
        Assert.True((await store.ApplyAsync(reverse,reverseConsents.Owner,reverseConsents.Risk,default)).Applied);
        await AssertEdge(f,Before,2);await AssertActivity(owner,Before);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ApplyAsync(request,consent.Owner,consent.Risk,default));
        await AssertEdge(f,Before,2);
    }

    [Fact]
    public async Task Stale_digest_bound_consent_and_lease_contract_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();await Seed(f);
        using var owner=await f.LoginAsync(RacRoles.Administrator);using var risk=await f.LoginAsync(RacRoles.RiskReviewer);
        var request=await Preview(owner);var consent=await Consents(f,request);
        var store=new RacOrganizationTransferRehearsalStore(f.Factory());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ApplyAsync(request,consent.Owner,consent.Owner,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ApplyAsync(request,consent.Owner,consent.Risk with {Approved=false},default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ApplyAsync(request,consent.Owner,consent.Risk with {ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(-1)},default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ApplyAsync(request,consent.Owner with {PreviewSha256=new string('B',64)},consent.Risk,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ApplyAsync(request,consent.Owner with {ExpiresUtc=DateTimeOffset.UtcNow.AddHours(1)},consent.Risk,default));
        await AssertEdge(f,Before,0);
        // Change even an unrelated registry rowversion after preview; digest is stale.
        await using(var db=f.Context())await db.OrganizationMembers.Where(x=>x.Id==Other).ExecuteUpdateAsync(x=>x.SetProperty(y=>y.Name,"changed fixture"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ApplyAsync(request,consent.Owner,consent.Risk,default));
        await AssertEdge(f,Before,0);
        var fresh=await Preview(owner);var freshConsents=await Consents(f,fresh);
        await using(var db=f.Context())await db.UserSessions.Where(x=>x.Id==freshConsents.Risk.SessionId).ExecuteDeleteAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ApplyAsync(fresh,freshConsents.Owner,freshConsents.Risk,default));
        await AssertEdge(f,Before,0);
    }

    [Fact]
    public async Task Competing_operations_same_preview_only_one_commits()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();await Seed(f);
        using var owner=await f.LoginAsync(RacRoles.Administrator);using var risk=await f.LoginAsync(RacRoles.RiskReviewer);
        var a=await Preview(owner);var b=await Preview(owner,Before,Other);var ca=await Consents(f,a);var cb=await Consents(f,b);
        async Task<bool> Run(RacOrganizationTransferRehearsalStore.Request r,
            (RacOrganizationTransferRehearsalStore.Consent Owner,RacOrganizationTransferRehearsalStore.Consent Risk) c)
        {
            try{return (await new RacOrganizationTransferRehearsalStore(f.Factory()).ApplyAsync(r,c.Owner,c.Risk,default)).Applied;}
            catch(InvalidOperationException){return false;}
        }
        var outcomes=await Task.WhenAll(Run(a,ca),Run(b,cb));
        Assert.Single(outcomes,x=>x);
        await AssertEdge(f,outcomes[0]?After:Other,1);
    }

    [Fact]
    public async Task Transaction_rolls_back_edge_and_audit_after_injected_save_failure()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();await Seed(f);
        using var owner=await f.LoginAsync(RacRoles.Administrator);using var risk=await f.LoginAsync(RacRoles.RiskReviewer);
        var request=await Preview(owner);var consent=await Consents(f,request);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>new RacOrganizationTransferRehearsalStore(f.FaultFactory()).ApplyAsync(request,consent.Owner,consent.Risk,default));
        await AssertEdge(f,Before,0);await AssertActivity(owner,Before);
        Assert.True((await new RacOrganizationTransferRehearsalStore(f.Factory()).ApplyAsync(request,consent.Owner,consent.Risk,default)).Applied);
        await AssertEdge(f,After,1);
    }

    [Fact]
    public async Task Non_fixture_database_rejected_before_connection()
    {
        // Nonexistent, invalid target. The guard must reject without attempting connection.
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=FORBIDDEN_NON_REHEARSAL_FIXTURE;Integrated Security=True;Pooling=False;Connect Timeout=1").Options;
        var request=new RacOrganizationTransferRehearsalStore.Request(Guid.NewGuid(),Member,Before,After,new string('A',64));
        var consent=new RacOrganizationTransferRehearsalStore.Consent(Guid.NewGuid(),Guid.NewGuid(),request.OperationId,request.ExpectedPreviewSha256,DateTimeOffset.UtcNow.AddMinutes(1),true);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>new RacOrganizationTransferRehearsalStore(new FactoryAdapter(options)).ApplyAsync(request,consent,consent with {ActorId=Guid.NewGuid(),SessionId=Guid.NewGuid()},default));
    }
    [Fact]
    public async Task Active_or_nonfixture_member_is_never_changed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.CreateAsync();await Seed(f);
        using var owner=await f.LoginAsync(RacRoles.Administrator);using var risk=await f.LoginAsync(RacRoles.RiskReviewer);
        var request=await Preview(owner);var consent=await Consents(f,request);
        var store=new RacOrganizationTransferRehearsalStore(f.Factory());
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ApplyAsync(request with { MemberId="miguel" },consent.Owner,consent.Risk,default));
        await using(var db=f.Context())await db.OrganizationMembers.Where(x=>x.Id==Member).ExecuteUpdateAsync(x=>x.SetProperty(y=>y.State,"ACTIVE"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ApplyAsync(request,consent.Owner,consent.Risk,default));
        await using(var db=f.Context())await db.OrganizationMembers.Where(x=>x.Id==Member).ExecuteUpdateAsync(x=>x.SetProperty(y=>y.State,"REGISTERED"));
        await AssertEdge(f,Before,0);
    }
}
