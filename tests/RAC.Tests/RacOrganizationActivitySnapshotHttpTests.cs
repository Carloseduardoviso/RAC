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

public sealed class RacOrganizationActivitySnapshotHttpTests
{
    private const string Path="/api/admin/agents/activity";
    private const string Request=Path;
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

    private sealed class ActivityCommandCounter:DbCommandInterceptor
    {
        public bool Armed;
        public int ActivityReads;
        public bool ReadsContent;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken cancellationToken=default)
        {
            if(Armed&&(command.CommandText.Contains("[AgentTasks]",StringComparison.Ordinal)||
                command.CommandText.Contains("[AgentMessages]",StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref ActivityReads);
                if(command.CommandText.Contains("[Description]",StringComparison.Ordinal)||
                    command.CommandText.Contains("[Content]",StringComparison.Ordinal))ReadsContent=true;
            }
            return ValueTask.FromResult(result);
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

        public static async Task<Fixture> CreateAsync(ExpireDuringRegistryRead? expiry=null,ActivityCommandCounter? counter=null)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_ORG_ACTIVITY_HTTP_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>{o.UseSqlServer(cs);if(expiry is not null)o.AddInterceptors(expiry);if(counter is not null)o.AddInterceptors(counter);});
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

    [Fact]
    public async Task Owner_activity_contract_is_current_canonical_metadata_and_no_store_even_on_denial()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anon=fixture.Client())await Expect(anon,Path,HttpStatusCode.Unauthorized);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Expect(op,Path,HttpStatusCode.Forbidden);
        using(var reviewer=await fixture.LoginAsync(RacRoles.RiskReviewer))await Expect(reviewer,Path,HttpStatusCode.Forbidden);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        using var response=await owner.GetAsync(Path);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root=doc.RootElement;Assert.Equal(new[]{"agents","observedUtc","tradingAuthorized"},root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x).ToArray());
        Assert.Equal(21,root.GetProperty("agents").GetArrayLength());Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
        var member=Assert.Single(root.GetProperty("agents").EnumerateArray(),x=>x.GetProperty("id").GetString()=="daniel");
        Assert.Equal("rebeca",member.GetProperty("reportsTo").GetString());
        Assert.Equal("REGISTERED",member.GetProperty("state").GetString());
        Assert.Equal("NOT_OBSERVED",member.GetProperty("heartbeat").GetProperty("status").GetString());
        Assert.False(member.GetProperty("heartbeat").GetProperty("tradingAuthorized").GetBoolean());
        Assert.Equal(new[]{"asset","heartbeat","id","lastMessageUtc","lastTaskUtc","messagesSent","name","reportsTo","role","state","taskCounts"},
            member.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task Malformed_hierarchy_or_registry_schema_never_publishes_snapshot()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Expect(owner,Path,HttpStatusCode.OK);
        await using(var db=fixture.Context())await db.OrganizationMembers.Where(x=>x.Id=="rebeca").ExecuteUpdateAsync(s=>s.SetProperty(x=>x.ReportsTo,"carlos"));
        await Expect(owner,Path,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.OrganizationMembers.Where(x=>x.Id=="rebeca").ExecuteUpdateAsync(s=>s.SetProperty(x=>x.ReportsTo,"ana"));
        await using(var db=fixture.Context())await db.OrganizationMembers.Where(x=>x.Id=="daniel").ExecuteUpdateAsync(s=>s.SetProperty(x=>x.State,"UNEXPECTED"));
        await Expect(owner,Path,HttpStatusCode.ServiceUnavailable);
        await using(var db=fixture.Context())await db.OrganizationMembers.Where(x=>x.Id=="daniel").ExecuteUpdateAsync(s=>s.SetProperty(x=>x.State,"REGISTERED"));
        await using(var db=fixture.Context())await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [__EFMigrationsHistory] WHERE MigrationId={Registry}");
        await Expect(owner,Path,HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Session_expiring_during_read_cannot_publish_activity()
    {
        if(!OperatingSystem.IsWindows())return;
        var interceptor=new ExpireDuringRegistryRead();
        await using var fixture=await Fixture.CreateAsync(interceptor);using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            var session=await db.UserSessions.SingleAsync(x=>x.UserId==fixture.OwnerId);
            session.ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(4);await db.SaveChangesAsync();
        }
        interceptor.Armed=true;
        await Expect(owner,Path,HttpStatusCode.Forbidden);
        Assert.True(interceptor.Hit);
    }

    [Fact]
    public async Task Activity_queries_are_constant_as_registry_grows_and_aggregate_metadata_is_exact()
    {
        if(!OperatingSystem.IsWindows())return;
        var counter=new ActivityCommandCounter();
        await using var fixture=await Fixture.CreateAsync(counter:counter);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var old=DateTimeOffset.UtcNow.AddMinutes(-10);
        var recent=old.AddMinutes(5);
        await using(var db=fixture.Context())
        {
            foreach(var (id,status,time) in new[]{("daniel","Pending",old),("daniel","Pending",recent),("daniel","Completed",old),("not-a-member","Invalid",recent)})
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist=id,Description="fixture content",Status=status,UpdatedUtc=time});
            foreach(var (id,time) in new[]{("daniel",old),("daniel",recent),("not-a-member",recent)})
                db.AgentMessages.Add(new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),Sender=id,Recipient="rebeca",Kind="Report",Content="fixture content",CreatedUtc=time});
            await db.SaveChangesAsync();
        }
        async Task<int> Read(int size)
        {
            counter.ActivityReads=0;counter.Armed=true;
            using var response=await owner.GetAsync(Path);counter.Armed=false;
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var agents=doc.RootElement.GetProperty("agents");
            Assert.Equal(size,agents.GetArrayLength());
            var daniel=Assert.Single(agents.EnumerateArray(),a=>a.GetProperty("id").GetString()=="daniel");
            Assert.Equal(new[]{("Completed",1),("Pending",2)},daniel.GetProperty("taskCounts").EnumerateArray()
                .Select(x=>(x.GetProperty("status").GetString()!,x.GetProperty("count").GetInt32())).OrderBy(x=>x.Item1).ToArray());
            Assert.Equal(recent,daniel.GetProperty("lastTaskUtc").GetDateTimeOffset());
            Assert.Equal(recent,daniel.GetProperty("lastMessageUtc").GetDateTimeOffset());
            Assert.Equal(2,daniel.GetProperty("messagesSent").GetInt32());
            var empty=Assert.Single(agents.EnumerateArray(),a=>a.GetProperty("id").GetString()=="ana");
            Assert.Empty(empty.GetProperty("taskCounts").EnumerateArray());
            Assert.Equal(JsonValueKind.Null,empty.GetProperty("lastTaskUtc").ValueKind);
            Assert.Equal(JsonValueKind.Null,empty.GetProperty("lastMessageUtc").ValueKind);
            Assert.Equal(0,empty.GetProperty("messagesSent").GetInt32());
            if(size==61)
            {
                foreach(var n in Enumerable.Range(0,40))
                {
                    var added=Assert.Single(agents.EnumerateArray(),a=>a.GetProperty("id").GetString()=="fixture-count-"+n);
                    var group=Assert.Single(added.GetProperty("taskCounts").EnumerateArray());
                    Assert.Equal("Running",group.GetProperty("status").GetString());
                    Assert.Equal(1,group.GetProperty("count").GetInt32());
                    Assert.Equal(old,added.GetProperty("lastTaskUtc").GetDateTimeOffset());
                    Assert.Equal(old,added.GetProperty("lastMessageUtc").GetDateTimeOffset());
                    Assert.Equal(1,added.GetProperty("messagesSent").GetInt32());
                }
            }
            Assert.False(counter.ReadsContent);
            return counter.ActivityReads;
        }
        var first=await Read(21);
        await using(var db=fixture.Context())
        {
            for(var n=0;n<40;n++)
            {
                var id="fixture-count-"+n;
                db.OrganizationMembers.Add(new RacOrganizationMember{Id=id,Name="Fixture",Role="AUDIT",ReportsTo="carlos",CreatedUtc=old});
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="carlos",Specialist=id,Description="fixture content",Status="Running",UpdatedUtc=old});
                db.AgentMessages.Add(new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),Sender=id,Recipient="carlos",Kind="Report",Content="fixture content",CreatedUtc=old});
            }
            await db.SaveChangesAsync();
        }
        var second=await Read(61);
        Assert.Equal(first,second);
        Assert.Equal(2,second);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("pending")]
    [InlineData("Pending ")]
    public async Task Noncanonical_task_status_cannot_be_hidden_by_grouping(string invalid)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await using(var db=fixture.Context())
        {
            foreach(var status in new[]{"Pending",invalid})
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="fixture content",Status=status,UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        await Expect(owner,Path,HttpStatusCode.ServiceUnavailable);
    }
}
