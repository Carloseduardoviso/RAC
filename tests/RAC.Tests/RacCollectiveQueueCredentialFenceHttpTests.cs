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

public sealed class RacCollectiveQueueCredentialFenceHttpTests
{
    private const string Path="/api/agents/me/collective-review-queue";

    private sealed class ExpiryDuringMemoryRead:DbCommandInterceptor
    {
        public bool Armed;
        public bool Hit;
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken ct=default)
        {
            if(Armed&&command.CommandText.Contains("[CollectiveMemory]",StringComparison.Ordinal))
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
        public Guid MemoryId{get;private set;}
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
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_QUEUE_FENCE_HTTP_"+Guid.NewGuid().ToString("N"),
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
            // authorization but before route dispatch. No production hook.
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
                const string doi="10.1234/fixture-queue-fence";
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi=doi,Title="Fixture",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi=doi,Category="METHOD",Term="Fixture",Evidence="Synthetic only",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                await db.SaveChangesAsync();
                var factory=app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
                fixture.MemoryId=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledge.Id,null,default);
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
        var entry=Assert.Single(body.RootElement.EnumerateArray());
        Assert.Equal(fixture.MemoryId,entry.GetProperty("id").GetGuid());
        Assert.Equal(new[]{"createdUtc","executionId","id","knowledgeId","registeredBy"},
            entry.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        await ExpectDenied(stale,HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Explicit_revocation_after_authentication_blocks_queue_and_anonymous_cannot_cache()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        var issued=await fixture.Credentials.IssueAsync("ana",1,default);
        fixture.AfterAuthentication=async()=>{Assert.True(await fixture.Credentials.RevokeAsync("ana",issued.Id,default));};
        using var client=fixture.Client(issued.Token);
        await ExpectDenied(client,HttpStatusCode.Forbidden);
        using var anon=fixture.Client();await ExpectDenied(anon,HttpStatusCode.Unauthorized);
        await using var db=fixture.Context();
        Assert.Single(await db.CollectiveMemory.ToListAsync());
        Assert.Empty(await db.CollectiveMemoryReviews.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());
        Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Credential_or_lease_expiry_during_queue_snapshot_blocks_publication(bool leaseOnly)
    {
        if(!OperatingSystem.IsWindows())return;
        var expiry=new ExpiryDuringMemoryRead();
        await using var fixture=await Fixture.CreateAsync(expiry);
        var issued=await fixture.Credentials.IssueAsync("ana",1,default);
        // Deterministic clock-window starts after authentication; credential
        // expires during the actual queue SELECT, never in surrounding setup.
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