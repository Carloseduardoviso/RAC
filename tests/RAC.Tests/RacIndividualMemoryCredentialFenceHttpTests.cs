using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacIndividualMemoryCredentialFenceHttpTests
{
    private const string Path="/api/agents/me/memory";

    private sealed class ExpiryDuringMemoryRead:DbCommandInterceptor
    {
        public bool Armed;
        public bool Hit;
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken ct=default)
        {
            if(Armed&&command.CommandText.Contains("[AgentMessages]",StringComparison.Ordinal))
            {
                Armed=false;Hit=true;
                await Task.Delay(TimeSpan.FromSeconds(7),ct);
            }
            return result;
        }
    }

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        public WebApplication App{get;}
        public RacAgentCredentialStore Credentials{get;}
        public Guid MessageId{get;}=Guid.NewGuid();
        public Guid TaskId{get;}=Guid.NewGuid();
        public Func<Task>? AfterAuthentication;
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app)
        {
            this.options=options;App=app;
            Credentials=new RacAgentCredentialStore(app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>());
        }
        public RacDbContext Context()=>new(options);
        public static async Task<Fixture> CreateAsync(ExpiryDuringMemoryRead? expiry=null)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_INDIVIDUAL_FENCE_HTTP_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>{o.UseSqlServer(cs);if(expiry is not null)o.AddInterceptors(expiry);});
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();
            var fixture=new Fixture(options,app);
            app.UseRacSecurity();
            // Fixture-only deterministic interleave after real bearer auth and
            // authorization but before individual memory route dispatch. No production hook.
            app.Use(async(context,next)=>
            {
                if(context.Request.Path==Path&&context.User.Identity?.IsAuthenticated==true)
                {
                    var hook=Interlocked.Exchange(ref fixture.AfterAuthentication,null);
                    if(hook is not null)await hook();
                }
                await next(context);
            });
            app.MapRacAuthentication();app.MapRacAgentAuthentication();
            try
            {
                await using var db=fixture.Context();
                await db.Database.MigrateAsync();
                var now=DateTimeOffset.UtcNow;
                db.AgentMessages.AddRange(
                    new RacAgentMessageRecord{Id=fixture.MessageId,CorrelationId=Guid.NewGuid(),Sender="daniel",Recipient="ana",Kind="Report",Content="Synthetic private body",CreatedUtc=now},
                    new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),Sender="gabriel",Recipient="rebeca",Kind="Report",Content="Synthetic unrelated body",CreatedUtc=now});
                db.AgentTasks.AddRange(
                    new RacAgentTaskRecord{Id=fixture.TaskId,Leader="ana",Specialist="daniel",Description="Synthetic private body",Status="Pending",UpdatedUtc=now},
                    new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="gabriel",Description="Synthetic unrelated body",Status="Pending",UpdatedUtc=now});
                await db.SaveChangesAsync();
                var factory=app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
                await new RacAgentHomologationStore(factory).StartAsync("ana",5,default);
                await app.StartAsync();
                return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public HttpClient Client(string? token=null)
        {
            var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){BaseAddress=new Uri(App.Urls.Single())};
            if(token is not null)client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
            return client;
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=Context();await db.Database.EnsureDeletedAsync();}
        }
    }

    private static async Task ExpectDenied(HttpClient client,HttpStatusCode status)
    {
        using var response=await client.GetAsync(Path);
        Assert.Equal(status,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(string.IsNullOrWhiteSpace(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Rotation_after_authentication_does_not_authorize_old_credential_by_new_one()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        var old=await fixture.Credentials.IssueAsync("ana",1,default);
        RacAgentCredentialStore.IssuedCredential? replacement=null;
        fixture.AfterAuthentication=async()=>{replacement=await fixture.Credentials.IssueAsync("ana",1,default);};
        using var stale=fixture.Client(old.Token);
        await ExpectDenied(stale,HttpStatusCode.Forbidden);
        Assert.NotNull(replacement);
        using var current=fixture.Client(replacement.Token);
        using var response=await current.GetAsync(Path);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root=body.RootElement;
        Assert.Equal(new[]{"memberId","messages","tasks"},root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal("ana",root.GetProperty("memberId").GetString());
        var message=Assert.Single(root.GetProperty("messages").EnumerateArray());
        Assert.Equal(fixture.MessageId,message.GetProperty("id").GetGuid());
        Assert.Equal(new[]{"correlationId","createdUtc","id","kind","recipient","sender"},message.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        var task=Assert.Single(root.GetProperty("tasks").EnumerateArray());
        Assert.Equal(fixture.TaskId,task.GetProperty("id").GetGuid());
        Assert.Equal(new[]{"attempts","id","leader","specialist","status","updatedUtc"},task.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        await ExpectDenied(stale,HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Explicit_revocation_after_authentication_blocks_individual_memory_and_anonymous_cannot_cache()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        var issued=await fixture.Credentials.IssueAsync("ana",1,default);
        fixture.AfterAuthentication=async()=>{Assert.True(await fixture.Credentials.RevokeAsync("ana",issued.Id,default));};
        using var client=fixture.Client(issued.Token);
        await ExpectDenied(client,HttpStatusCode.Forbidden);
        using var anon=fixture.Client();await ExpectDenied(anon,HttpStatusCode.Unauthorized);
        await using var db=fixture.Context();
        Assert.Equal(2,await db.AgentMessages.CountAsync());
        Assert.Equal(2,await db.AgentTasks.CountAsync());
        Assert.Empty(await db.CollectiveMemoryReviews.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());
        Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Credential_or_lease_expiry_during_individual_memory_snapshot_blocks_publication(bool leaseOnly)
    {
        if(!OperatingSystem.IsWindows())return;
        var expiry=new ExpiryDuringMemoryRead();
        await using var fixture=await Fixture.CreateAsync(expiry);
        var issued=await fixture.Credentials.IssueAsync("ana",1,default);
        // Deterministic clock-window starts after authentication; credential
        // expires during the actual message SELECT, never in surrounding setup.
        fixture.AfterAuthentication=async()=>
        {
            await using var db=fixture.Context();
            var now=DateTimeOffset.UtcNow;
            if(leaseOnly)
                db.OrganizationLifecycle.Add(new RacOrganizationLifecycle{MemberId="ana",State="ACTIVE",RecordedUtc=now,
                    Reason="HOMOLOGATION_START:"+now.AddSeconds(5).UtcDateTime.ToString("O")});
            else
            {
                var row=await db.AgentCredentials.SingleAsync(x=>x.Id==issued.Id);
                row.ExpiresUtc=now.AddSeconds(5);
            }
            await db.SaveChangesAsync();
            expiry.Armed=true;
        };
        using var client=fixture.Client(issued.Token);
        await ExpectDenied(client,HttpStatusCode.Forbidden);
        Assert.True(expiry.Hit);
    }
}