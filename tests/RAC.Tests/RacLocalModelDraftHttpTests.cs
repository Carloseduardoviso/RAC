using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLocalModelDraftHttpTests
{
    private const string Path="/api/admin/local-model-drafts";
    private const string History=Path+"/history";
    private const string Flag="Specialists:AnaAdvisory:LocalChecklist:DraftManagement:Enabled";
    private const string EndpointKey="Specialists:AnaAdvisory:LocalChecklist:Endpoint";
    private const string PriorMigration="20261223150000_LocalChecklistJob";
    private static readonly string Pin=new('a',64);
    private const string PrivateSentinel="PRIVATE_FORBIDDEN_FIELD";

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        private readonly TcpListener modelFixture;
        public WebApplication App{get;}
        public string Endpoint{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,TcpListener listener,string endpoint)
        {this.options=options;App=app;modelFixture=listener;Endpoint=endpoint;}
        public RacDbContext Context()=>new(options);
        public bool ModelContacted=>modelFixture.Pending();

        public static async Task<Fixture> StartAsync(string? enabled="true",bool currentSchema=true,bool validEndpoint=true)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_LOCAL_DRAFT_HTTP_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var modelFixture=new TcpListener(IPAddress.Loopback,0);modelFixture.Start();
            var endpoint="http://127.0.0.1:"+((IPEndPoint)modelFixture.LocalEndpoint).Port;
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration[Flag]=enabled;
            builder.Configuration[EndpointKey]=validEndpoint?endpoint:"http://localhost:11434";
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacLocalModelDraftManagement(builder.Configuration);
            var app=builder.Build();
            app.UseRacSecurity();app.MapRacAuthentication();app.MapRacLocalModelDraftManagement();
            var f=new Fixture(options,app,modelFixture,endpoint);
            try
            {
                await using var db=f.Context();
                if(currentSchema)await db.Database.MigrateAsync();
                else await db.GetService<IMigrator>().MigrateAsync(PriorMigration);
                foreach(var (name,role) in new[]{("owner-a",RacRoles.Administrator),("owner-b",RacRoles.Administrator),("operator",RacRoles.Operator)})
                {
                    var user=new RacUser{Id=Guid.NewGuid(),UserName=name,NormalizedUserName=name.ToUpperInvariant(),Role=role,PasswordHash="",Enabled=true};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,f.password);db.Users.Add(user);
                }
                await db.SaveChangesAsync();await app.StartAsync();return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        public HttpClient Client()=>new(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(App.Urls.Single())};
        public async Task<HttpClient> LoginAsync(string name="owner-a")
        {
            var client=Client();
            using var login=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login");
            login.Headers.Add(RacAuthentication.CsrfHeader,"1");
            login.Content=JsonContent.Create(new{UserName=name,Password=password});
            using var response=await client.SendAsync(login);
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            return client;
        }
        public async Task<int> CountAsync()
        {
            await using var db=Context();
            return await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM rac_ai.LocalModelDraftRevisions").SingleAsync();
        }
        public async ValueTask DisposeAsync()
        {
            modelFixture.Stop();
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=Context();await db.Database.EnsureDeletedAsync();}
        }
    }

    private static string Body(Guid id,long revision=0,string operation="CREATE",string name="fixture:1b")=>
        JsonSerializer.Serialize(new{requestId=id.ToString("D"),expectedRevision=revision,operation,
            models=operation=="ARCHIVE"?[]:new[]{new{name,digest=Pin,task="ANA_CHECKLIST",qualityBasisPoints=8000,
                latencyMilliseconds=1000,contextTokens=1024,capacitySlots=1}}});

    private static async Task<JsonElement> Call(Fixture f,HttpClient client,HttpMethod method,string target,HttpStatusCode expected,
        string? body=null,bool csrf=true,string contentType="application/json")
    {
        using var req=new HttpRequestMessage(method,new Uri(client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target,
            new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        if(csrf)req.Headers.Add(RacAuthentication.CsrfHeader,"1");
        if(body is not null)req.Content=new StringContent(body,Encoding.UTF8,contentType);
        using var response=await client.SendAsync(req);
        Assert.Equal(expected,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var raw=await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Pin,raw);
        Assert.DoesNotContain(f.Endpoint,raw);
        Assert.DoesNotContain(PrivateSentinel,raw);
        if(expected!=HttpStatusCode.OK){Assert.True(string.IsNullOrWhiteSpace(raw));return default;}
        using var doc=JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }

    private static void AssertReceipt(JsonElement row,long revision,string state)
    {
        Assert.Equal(new[]{"activationAuthorized","id","recordedUtc","revision","state","tradingAuthorized"},
            row.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
        Assert.Equal(revision,row.GetProperty("revision").GetInt64());
        Assert.Equal(state,row.GetProperty("state").GetString());
        Assert.NotEqual(Guid.Empty,row.GetProperty("id").GetGuid());
        Assert.False(row.GetProperty("activationAuthorized").GetBoolean());
        Assert.False(row.GetProperty("tradingAuthorized").GetBoolean());
    }
    private static JsonElement Items(JsonElement history)
    {
        Assert.Equal(new[]{"items","nextAfterRevision"},history.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
        return history.GetProperty("items");
    }

    [Fact]
    public async Task Owner_draft_lifecycle_and_history_are_session_bound_and_private()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.StartAsync();
        using var a=await f.LoginAsync();using var b=await f.LoginAsync("owner-b");
        var id=Guid.NewGuid();var original=Body(id);
        Assert.Empty(Items(await Call(f,a,HttpMethod.Get,History,HttpStatusCode.OK)).EnumerateArray());
        var first=await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.OK,original);
        AssertReceipt(first,1,"DRAFT");
        var replay=await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.OK,original);
        Assert.Equal(first.GetRawText(),replay.GetRawText());
        await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.Conflict,Body(id,name:"fixture:2b"));
        await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.Conflict,Body(Guid.NewGuid(),0,"REPLACE"));
        var replacement=await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.OK,Body(Guid.NewGuid(),1,"REPLACE","fixture:2b"));
        AssertReceipt(replacement,2,"DRAFT");
        var view=Items(await Call(f,a,HttpMethod.Get,History,HttpStatusCode.OK)).EnumerateArray().ToArray();
        Assert.Equal(2,view.Length);
        Assert.Equal("fixture:1b",view[0].GetProperty("models")[0].GetProperty("name").GetString());
        Assert.Equal("fixture:2b",view[1].GetProperty("models")[0].GetProperty("name").GetString());
        Assert.False(view[0].GetProperty("measurementsVerified").GetBoolean());
        Assert.False(view[0].GetProperty("licenseVerified").GetBoolean());
        Assert.False(view[0].GetProperty("activationAuthorized").GetBoolean());
        Assert.Single(Items(await Call(f,a,HttpMethod.Get,History+"?after=1",HttpStatusCode.OK)).EnumerateArray());
        Assert.Empty(Items(await Call(f,b,HttpMethod.Get,History,HttpStatusCode.OK)).EnumerateArray());
        var other=await Call(f,b,HttpMethod.Post,Path,HttpStatusCode.OK,original);
        AssertReceipt(other,1,"DRAFT");
        Assert.NotEqual(first.GetProperty("id").GetGuid(),other.GetProperty("id").GetGuid());
        var archive=await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.OK,Body(Guid.NewGuid(),2,"ARCHIVE"));
        AssertReceipt(archive,3,"ARCHIVED");
        Assert.Equal(4,await f.CountAsync());
        Assert.False(f.ModelContacted);
        await using var db=f.Context();
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Owner_only_CSRF_literal_routes_and_bounded_strict_body_reject_overrides()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.StartAsync();
        using var anonymous=f.Client();using var op=await f.LoginAsync("operator");using var a=await f.LoginAsync();
        var body=Body(Guid.NewGuid());
        await Call(f,anonymous,HttpMethod.Get,History,HttpStatusCode.Unauthorized);
        await Call(f,op,HttpMethod.Post,Path,HttpStatusCode.Forbidden,body);
        await Call(f,a,HttpMethod.Get,History,HttpStatusCode.Forbidden,csrf:false);
        await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.Forbidden,body,csrf:false);
        foreach(var target in new[]{History+"?",History+"?after=01",History+"?after=-1",History+"?after=257",History+"?after=1&after=2",History+"?model=fixture:1b"})
            await Call(f,a,HttpMethod.Get,target,HttpStatusCode.BadRequest);
        await Call(f,a,HttpMethod.Get,History,HttpStatusCode.BadRequest,"{}");
        await Call(f,a,HttpMethod.Post,Path+"?endpoint=override",HttpStatusCode.BadRequest,body);
        await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.UnsupportedMediaType,body,contentType:"text/plain");
        await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.RequestEntityTooLarge,new string('x',8193));
        foreach(var invalid in new[]
        {
            "null","{}",body[..^1]+",\"endpoint\":\""+PrivateSentinel+"\"}",
            body[..^1]+",\"ownerId\":\""+PrivateSentinel+"\"}",
            body[..^1]+",\"operation\":\"ARCHIVE\"}",
            body.Replace("\"operation\"","\"Operation\""),
            body.Replace(Pin,PrivateSentinel),
            body.Replace("fixture:1b","fixture:cloud"),
            body.Replace("\"capacitySlots\":1","\"capacitySlots\":2"),
            body.Replace("\"capacitySlots\":1","\"capacitySlots\":1,\"extra\":\""+PrivateSentinel+"\"")
        })
            await Call(f,a,HttpMethod.Post,Path,HttpStatusCode.BadRequest,invalid);
        Assert.Equal(0,await f.CountAsync());Assert.False(f.ModelContacted);
    }

    [Theory]
    [InlineData("startup-off")]
    [InlineData("revoked")]
    [InlineData("endpoint-changed")]
    [InlineData("endpoint-invalid")]
    [InlineData("schema-missing")]
    public async Task Unavailable_management_never_creates_runtime_authority(string scenario)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.StartAsync(scenario=="startup-off"?null:"true",
            currentSchema:scenario!="schema-missing",validEndpoint:scenario!="endpoint-invalid");
        using var owner=await f.LoginAsync();
        if(scenario=="startup-off")f.App.Configuration[Flag]="true";
        if(scenario=="revoked")f.App.Configuration[Flag]="false";
        if(scenario=="endpoint-changed")f.App.Configuration[EndpointKey]="http://127.0.0.1:11435";
        await Call(f,owner,HttpMethod.Get,History,HttpStatusCode.ServiceUnavailable);
        await Call(f,owner,HttpMethod.Post,Path,HttpStatusCode.ServiceUnavailable,Body(Guid.NewGuid()));
        if(scenario!="schema-missing")Assert.Equal(0,await f.CountAsync());
        Assert.False(f.ModelContacted);
    }

    [Fact]
    public async Task Store_session_revalidation_blocks_revoked_session_even_with_previously_valid_principal()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.StartAsync();using var owner=await f.LoginAsync();
        ClaimsPrincipal stale;
        await using(var db=f.Context())
        {
            var user=await db.Users.SingleAsync(x=>x.UserName=="owner-a");
            var session=await db.UserSessions.SingleAsync(x=>x.UserId==user.Id);
            stale=new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier,user.Id.ToString("D")),
                new Claim(ClaimTypes.Name,user.UserName),new Claim(ClaimTypes.Role,user.Role),
                new Claim("rac:session-id",session.Id.ToString("D")),
                new Claim("rac:password-version",Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(user.PasswordHash))))],
                RacAuthentication.Scheme));
            db.UserSessions.Remove(session);await db.SaveChangesAsync();
        }
        await Call(f,owner,HttpMethod.Get,History,HttpStatusCode.Unauthorized);
        var store=new RacLocalModelDraftStore(f.App.Services.GetRequiredService<IDbContextFactory<RacDbContext>>());
        var draft=new RacLocalModelDraftStore.DraftRequest(Guid.NewGuid(),0,"CREATE",
            [new("fixture:1b",Pin,"ANA_CHECKLIST",8000,1000,1024,1)]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.SaveSessionAsync(stale,draft,f.Endpoint,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.HistorySessionAsync(stale,0,20,default));
        Assert.Equal(0,await f.CountAsync());Assert.False(f.ModelContacted);
    }
}
