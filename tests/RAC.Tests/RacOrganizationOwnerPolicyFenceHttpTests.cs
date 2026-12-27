using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationOwnerPolicyFenceHttpTests
{
    private const string Budget="/api/admin/organization/compute-budget";
    private const string Policy="/api/admin/organization/evaluation-policy";
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class DelayAtCommand:DbCommandInterceptor
    {
        public string? Match;
        public bool Hit;
        private async Task PauseAsync(DbCommand command,CancellationToken ct)
        {
            if(Match is { } match&&command.CommandText.Contains(match,StringComparison.Ordinal))
            {
                Match=null;Hit=true;
                await Task.Delay(TimeSpan.FromSeconds(7),ct);
            }
        }
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken ct=default)
        {await PauseAsync(command,ct);return result;}
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<int> result,CancellationToken ct=default)
        {await PauseAsync(command,ct);return result;}
    }
    private sealed class CommitRace:DbTransactionInterceptor
    {
        public Func<Task>? AfterCommit;
        public bool Hit;
        public override async Task TransactionCommittedAsync(DbTransaction transaction,TransactionEndEventData eventData,CancellationToken ct=default)
        {
            if(AfterCommit is { } callback)
            {
                AfterCommit=null;Hit=true;
                await callback();
            }
        }
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public Guid OwnerId{get;}=Guid.NewGuid();
        public WebApplication App{get;}
        public Func<Task>? AfterAuthentication;
        public bool FenceHookHit;
        public IDbContextFactory<RacDbContext> PlainFactory=>new Factory(options);
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app){this.options=options;App=app;}
        public RacDbContext Context()=>new(options);
        public static async Task<Fixture> CreateAsync(DelayAtCommand? delay=null,CommitRace? race=null)
        {
            var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_OWNER_POLICY_FENCE_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15}.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>{o.UseSqlServer(cs);if(delay is not null)o.AddInterceptors(delay);if(race is not null)o.AddInterceptors(race);});
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();app.UseRacSecurity();
            var fixture=new Fixture(options,app);
            // Fixture-only hook: cookie already authenticated and authorized.
            app.Use(async (HttpContext context,RequestDelegate next)=>{
                if(context.Request.Method=="POST"&&context.Request.Path.Value is Budget or Policy&&fixture.AfterAuthentication is { } callback)
                {
                    fixture.AfterAuthentication=null;
                    Assert.True(context.User.Identity?.IsAuthenticated);Assert.True(context.User.IsInRole(RacRoles.Administrator));
                    fixture.FenceHookHit=true;await callback();
                }
                await next(context);
            });
            app.MapRacAuthentication();app.MapRacAgentAuthentication();
            try
            {
                await using var db=fixture.Context();await db.Database.MigrateAsync();
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?fixture.OwnerId:Guid.NewGuid(),
                        UserName=role,NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,fixture.password);
                    db.Users.Add(user);
                }
                await db.SaveChangesAsync();await app.StartAsync();return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public async Task<HttpClient> LoginAsync(string role=RacRoles.Administrator)
        {
            var client=new HttpClient(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(App.Urls.Single())};
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            using var login=await client.PostAsJsonAsync("/api/auth/login",new{UserName=role,Password=password});
            Assert.Equal(HttpStatusCode.OK,login.StatusCode);return client;
        }
        public async Task ExpireSoonAsync()
        {
            await using var db=Context();
            var session=await db.UserSessions.SingleAsync(x=>x.UserId==OwnerId);
            session.ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(5);await db.SaveChangesAsync();
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=Context();await db.Database.EnsureDeletedAsync();}
        }
    }
    private static async Task<JsonElement> Call(HttpClient client,string path,object body,HttpStatusCode expected)
    {
        using var response=await client.PostAsJsonAsync(path,body);
        Assert.Equal(expected,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        var text=await response.Content.ReadAsStringAsync();
        if(expected==HttpStatusCode.Forbidden){Assert.True(string.IsNullOrWhiteSpace(text));return default;}
        if(expected!=HttpStatusCode.OK)return default;
        using var doc=JsonDocument.Parse(text);return doc.RootElement.Clone();
    }
    private static object CreateBody(string path)=>path==Budget?new{ApprovedUnits=100L}:new{IntervalSeconds=120,RequiredGaps=3};
    private static async Task AssertState(Fixture fixture,int count,long? budget=null,int? seconds=null,int? gaps=null)
    {
        await using var db=fixture.Context();
        Assert.Equal(budget,await db.OrganizationComputeBudgets.Select(x=>(long?)x.ApprovedUnits).SingleOrDefaultAsync());
        Assert.Equal(seconds,await db.OrganizationEvaluationPolicies.Select(x=>(int?)x.IntervalSeconds).SingleOrDefaultAsync());
        Assert.Equal(gaps,await db.OrganizationEvaluationPolicies.Select(x=>(int?)x.RequiredGaps).SingleOrDefaultAsync());
        var budgetAudit=await db.OrganizationComputeBudgetChanges.AsNoTracking().ToListAsync();
        var policyAudit=await db.OrganizationEvaluationPolicyChanges.AsNoTracking().ToListAsync();
        Assert.Equal(count,budgetAudit.Count+policyAudit.Count);
        Assert.All(budgetAudit,x=>Assert.Equal(fixture.OwnerId,x.OwnerId));
        Assert.All(policyAudit,x=>Assert.Equal(fixture.OwnerId,x.OwnerId));
        Assert.False(await db.OrganizationComputeReservations.AnyAsync());Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
    }

    [Theory]
    [InlineData(Budget,"revoke")]
    [InlineData(Policy,"revoke")]
    [InlineData(Budget,"downgrade")]
    [InlineData(Policy,"downgrade")]
    [InlineData(Budget,"replace-session")]
    [InlineData(Policy,"replace-session")]
    public async Task Revoked_or_downgraded_owner_after_cookie_authentication_cannot_mutate(string path,string fault)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync();
        fixture.AfterAuthentication=async()=>{
            await using var db=fixture.Context();
            if(fault is "revoke" or "replace-session")
            {
                await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
                if(fault=="replace-session")
                {
                    db.UserSessions.Add(new RacUserSession{Id=Guid.NewGuid(),UserId=fixture.OwnerId,ExpiresUtc=DateTimeOffset.UtcNow.AddHours(1)});
                    await db.SaveChangesAsync();
                }
            }
            else{var user=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);user.Role=RacRoles.Operator;await db.SaveChangesAsync();}
        };
        await Call(owner,path,CreateBody(path),HttpStatusCode.Forbidden);
        Assert.True(fixture.FenceHookHit);await AssertState(fixture,0);
    }

    [Theory]
    [InlineData(Budget)]
    [InlineData(Policy)]
    public async Task Owner_expiring_during_save_rolls_back_policy_and_audit(string path)
    {
        if(!OperatingSystem.IsWindows())return;
        var delay=new DelayAtCommand();
        await using var fixture=await Fixture.CreateAsync(delay);using var owner=await fixture.LoginAsync();
        await fixture.ExpireSoonAsync();
        delay.Match=path==Budget?"INSERT INTO [rac].[OrganizationComputeBudgetChanges]":"INSERT INTO [rac].[OrganizationEvaluationPolicyChanges]";
        await Call(owner,path,CreateBody(path),HttpStatusCode.Forbidden);
        Assert.True(delay.Hit);await AssertState(fixture,0);
    }

    [Theory]
    [InlineData(Budget)]
    [InlineData(Policy)]
    public async Task Expired_owner_cannot_receive_noop_success_or_change_audit(string path)
    {
        if(!OperatingSystem.IsWindows())return;
        var delay=new DelayAtCommand();
        await using var fixture=await Fixture.CreateAsync(delay);using var owner=await fixture.LoginAsync();
        var created=await Call(owner,path,CreateBody(path),HttpStatusCode.OK);Assert.True(created.GetProperty("changed").GetBoolean());
        object repeated=path==Budget?new{ApprovedUnits=100L,ExpectedUnits=100L}:
            new{IntervalSeconds=120,RequiredGaps=3,ExpectedRecordedUtc=created.GetProperty("recordedUtc").GetDateTimeOffset()};
        await fixture.ExpireSoonAsync();
        delay.Match=path==Budget?"FROM [rac].[OrganizationComputeBudgets]":"FROM [rac].[OrganizationEvaluationPolicies]";
        await Call(owner,path,repeated,HttpStatusCode.Forbidden);Assert.True(delay.Hit);
        if(path==Budget)await AssertState(fixture,1,budget:100);
        else await AssertState(fixture,1,seconds:120,gaps:3);
    }

    [Fact]
    public async Task Policy_response_reflects_own_committed_snapshot_even_after_intervening_commit()
    {
        if(!OperatingSystem.IsWindows())return;
        var race=new CommitRace();await using var fixture=await Fixture.CreateAsync(race:race);
        using var owner=await fixture.LoginAsync();
        DateTimeOffset originalRecorded=default;
        race.AfterCommit=async()=>{
            var plain=new RacOrganizationEvaluationPolicyStore(fixture.PlainFactory);
            var original=await plain.ReadAsync(default);
            Assert.NotNull(original);Assert.Equal(120,original.IntervalSeconds);originalRecorded=original.RecordedUtc;
            Assert.True(await plain.SetAsync(240,4,originalRecorded,fixture.OwnerId,default));
        };
        var response=await Call(owner,Policy,CreateBody(Policy),HttpStatusCode.OK);
        Assert.True(race.Hit);
        Assert.True(response.GetProperty("changed").GetBoolean());
        Assert.Equal(120,response.GetProperty("intervalSeconds").GetInt32());
        Assert.Equal(3,response.GetProperty("requiredGaps").GetInt32());
        Assert.Equal(originalRecorded,response.GetProperty("recordedUtc").GetDateTimeOffset());
        Assert.False(response.GetProperty("tradingAuthorized").GetBoolean());
        await AssertState(fixture,2,seconds:240,gaps:4);
    }

    [Theory]
    [InlineData(Budget)]
    [InlineData(Policy)]
    public async Task Owner_expiring_during_update_preserves_previous_policy_and_audit(string path)
    {
        if(!OperatingSystem.IsWindows())return;
        var delay=new DelayAtCommand();
        await using var fixture=await Fixture.CreateAsync(delay);using var owner=await fixture.LoginAsync();
        var original=await Call(owner,path,CreateBody(path),HttpStatusCode.OK);
        object update=path==Budget?new{ApprovedUnits=200L,ExpectedUnits=100L}:
            new{IntervalSeconds=240,RequiredGaps=4,ExpectedRecordedUtc=original.GetProperty("recordedUtc").GetDateTimeOffset()};
        await fixture.ExpireSoonAsync();
        delay.Match=path==Budget?"INSERT INTO [rac].[OrganizationComputeBudgetChanges]":"INSERT INTO [rac].[OrganizationEvaluationPolicyChanges]";
        await Call(owner,path,update,HttpStatusCode.Forbidden);Assert.True(delay.Hit);
        if(path==Budget)await AssertState(fixture,1,budget:100);
        else
        {
            await AssertState(fixture,1,seconds:120,gaps:3);
            await using var check=fixture.Context();
            Assert.Equal(original.GetProperty("recordedUtc").GetDateTimeOffset(),
                (await check.OrganizationEvaluationPolicies.SingleAsync()).RecordedUtc);
        }
    }

    [Fact]
    public async Task Policy_noop_response_is_own_snapshot_even_if_other_owner_write_follows()
    {
        if(!OperatingSystem.IsWindows())return;
        var race=new CommitRace();await using var fixture=await Fixture.CreateAsync(race:race);
        using var owner=await fixture.LoginAsync();
        var initial=await Call(owner,Policy,CreateBody(Policy),HttpStatusCode.OK);
        var recorded=initial.GetProperty("recordedUtc").GetDateTimeOffset();
        race.AfterCommit=async()=>{
            var plain=new RacOrganizationEvaluationPolicyStore(fixture.PlainFactory);
            Assert.True(await plain.SetAsync(240,4,recorded,fixture.OwnerId,default));
        };
        var response=await Call(owner,Policy,new{IntervalSeconds=120,RequiredGaps=3,ExpectedRecordedUtc=recorded},HttpStatusCode.OK);
        Assert.True(race.Hit);Assert.False(response.GetProperty("changed").GetBoolean());
        Assert.Equal(120,response.GetProperty("intervalSeconds").GetInt32());
        Assert.Equal(3,response.GetProperty("requiredGaps").GetInt32());
        Assert.Equal(recorded,response.GetProperty("recordedUtc").GetDateTimeOffset());
        Assert.False(response.GetProperty("tradingAuthorized").GetBoolean());
        await AssertState(fixture,2,seconds:240,gaps:4);
    }
}
