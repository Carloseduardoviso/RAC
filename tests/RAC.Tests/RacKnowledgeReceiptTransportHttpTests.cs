using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacKnowledgeReceiptTransportHttpTests
{
    private const string Path="/api/admin/brain/knowledge-receipts";
    private const string Flag="Brain:KnowledgeReceiptTransport:Enabled";
    private const string Prefix="RAC_KNOWLEDGE_ACL_HTTP_";
    private static readonly string Rights=new('A',64),Custody=new('B',64);

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string catalog=Prefix+Guid.NewGuid().ToString("N");
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        private readonly DbContextOptions<RacDbContext> options;
        public WebApplication App{get;}
        public Guid Reviewer{get;}=Guid.NewGuid();
        public Guid Owner{get;}=Guid.NewGuid();
        public Guid Memory{get;private set;}
        private bool owned;

        private Fixture(WebApplicationBuilder builder,string? flag)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=catalog,
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration[Flag]=flag;
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacKnowledgeReceiptTransport(builder.Configuration);
            App=builder.Build();
            App.UseRacKnowledgeReceiptBoundary();
            App.UseRacSecurity();
            App.MapRacAuthentication();
            App.MapRacKnowledgeReceiptTransport();
        }
        public RacDbContext Db()=>new(options);
        private void RequireConnection(RacDbContext db)
        {
            var cs=new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            Assert.Equal(@"(localdb)\MSSQLLocalDB",cs.DataSource);
            Assert.Equal(catalog,cs.InitialCatalog);
            Assert.StartsWith(Prefix,catalog);
            Assert.True(cs.IntegratedSecurity);
        }
        private async Task RequireIdentity(RacDbContext db)
        {
            RequireConnection(db);
            await db.Database.OpenConnectionAsync();
            try
            {
                await using var cmd=db.Database.GetDbConnection().CreateCommand();
                cmd.CommandText="SELECT DB_NAME()";
                Assert.Equal(catalog,(string?)await cmd.ExecuteScalarAsync());
            }
            finally{await db.Database.CloseConnectionAsync();}
        }
        public static async Task<Fixture> Start(string? flag="true")
        {
            var f=new Fixture(WebApplication.CreateBuilder(),flag);
            try
            {
                await using(var db=f.Db())
                {
                    f.RequireConnection(db);
                    Assert.False(await db.Database.CanConnectAsync());
                    f.owned=true;
                    await db.Database.MigrateAsync();
                    await f.RequireIdentity(db);
                    foreach(var (id,name,role) in new[]{
                        (f.Owner,"acl-owner",RacRoles.Administrator),
                        (Guid.NewGuid(),"acl-other-owner",RacRoles.Administrator),
                        (f.Reviewer,"acl-reviewer",RacRoles.RiskReviewer),
                        (Guid.NewGuid(),"acl-other-reviewer",RacRoles.RiskReviewer),
                        (Guid.NewGuid(),"acl-operator",RacRoles.Operator)})
                    {
                        var user=new RacUser{Id=id,UserName=name,NormalizedUserName=name.ToUpperInvariant(),Role=role,PasswordHash="",Enabled=true};
                        user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,f.password);
                        db.Users.Add(user);
                    }
                    var now=DateTimeOffset.UtcNow;
                    db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/acl-http-fixture",Title="private-fixture-title",AuthorsJson="[]",DiscoveredUtc=now});
                    var knowledge=new ResearchKnowledgeRecord{Doi="10.1234/acl-http-fixture",Category="METHOD",Term="Fixture",Evidence="private-fixture-document",ExtractedUtc=now};
                    db.ResearchKnowledge.Add(knowledge);
                    await db.SaveChangesAsync();
                    var factory=f.App.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
                    f.Memory=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledge.Id,null,default);
                }
                await f.App.StartAsync();
                return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        public HttpClient Client()=>new(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(App.Urls.Single())};
        public async Task<HttpClient> Login(string name="acl-owner")
        {
            var client=Client();
            using var login=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login");
            login.Headers.Add(RacAuthentication.CsrfHeader,"1");
            login.Content=JsonContent.Create(new{UserName=name,Password=password});
            using var response=await client.SendAsync(login);
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            return client;
        }
        public async Task AssertCounts(int declarations,int events)
        {
            await using var db=Db();
            Assert.Equal(declarations,await db.Set<RacKnowledgeAclDeclaration>().CountAsync());
            Assert.Equal(events,await db.Set<RacKnowledgeAclReceiptEvent>().CountAsync());
            Assert.Single(await db.CollectiveMemory.ToArrayAsync());
            Assert.Empty(await db.CollectiveMemoryReviews.ToArrayAsync());
            Assert.Empty(await db.ResearchLicenses.ToArrayAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally
            {
                await App.DisposeAsync();
                if(owned)
                {
                    await using var db=Db();
                    RequireConnection(db);
                    if(await db.Database.CanConnectAsync())
                    {
                        await RequireIdentity(db);
                        Assert.True(await db.Database.EnsureDeletedAsync());
                        Assert.False(await db.Database.CanConnectAsync());
                    }
                }
            }
        }
        public string Declare(bool acknowledged=true)=>JsonSerializer.Serialize(new{
            memoryId=Memory.ToString("D"),reviewerUserId=Reviewer.ToString("D"),
            rightsEvidenceSha256=Rights,custodyEvidenceSha256=Custody,
            expiresUtc=DateTimeOffset.UtcNow.AddMinutes(10).ToString("O",CultureInfo.InvariantCulture),declarationAcknowledged=acknowledged});
        public string Bind(Guid id,bool acknowledged=true)=>JsonSerializer.Serialize(new{
            declarationId=id.ToString("D"),memoryId=Memory.ToString("D"),declarationAcknowledged=acknowledged});
        public string Review(Guid id,bool approved=true)=>JsonSerializer.Serialize(new{
            declarationId=id.ToString("D"),memoryId=Memory.ToString("D"),rightsEvidenceSha256=Rights,custodyEvidenceSha256=Custody,
            approved,declarationAcknowledged=true});
    }

    private static async Task<JsonElement> Call(Fixture f,HttpClient client,string target,HttpStatusCode expected,
        string body,bool csrf=true,string contentType="application/json")
    {
        using var request=new HttpRequestMessage(HttpMethod.Post,new Uri(client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target,
            new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        if(csrf)request.Headers.Add(RacAuthentication.CsrfHeader,"1");
        request.Content=new StringContent(body,Encoding.UTF8,contentType);
        using var response=await client.SendAsync(request);
        Assert.Equal(expected,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var raw=await response.Content.ReadAsStringAsync();
        foreach(var marker in new[]{Rights,Custody,f.Owner.ToString("D"),f.Reviewer.ToString("D"),f.Memory.ToString("D"),
            "private-fixture-title","private-fixture-document","10.1234/acl-http-fixture","acl-owner","acl-reviewer"})
            Assert.DoesNotContain(marker,raw,StringComparison.OrdinalIgnoreCase);
        if(expected!=HttpStatusCode.OK){Assert.True(string.IsNullOrWhiteSpace(raw));return default;}
        using var doc=JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
    private static Guid Receipt(JsonElement row,string status)
    {
        Assert.Equal(new[]{"canPersistEmbedding","canRetrieve","id","licenseVerified","reviewerIdentityVerified","scopeVerified","status","tradingAuthorized"},
            row.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
        Assert.Equal(status,row.GetProperty("status").GetString());
        foreach(var flag in new[]{"scopeVerified","licenseVerified","reviewerIdentityVerified","canPersistEmbedding","canRetrieve","tradingAuthorized"})
            Assert.False(row.GetProperty(flag).GetBoolean());
        var id=row.GetProperty("id").GetGuid();
        Assert.NotEqual(Guid.Empty,id);
        return id;
    }

    [Fact]
    public async Task Disabled_at_start_cannot_be_enabled_later_and_writes_nothing()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.Start(null);
        using var owner=await f.Login();
        await Call(f,owner,Path+"/declare",HttpStatusCode.ServiceUnavailable,f.Declare());
        f.App.Configuration[Flag]="true";
        await Call(f,owner,Path+"/declare",HttpStatusCode.ServiceUnavailable,f.Declare());
        await f.AssertCounts(0,0);
    }

    [Fact]
    public async Task Lifecycle_is_manual_private_and_bound_to_exact_owner_and_reviewer()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.Start();
        using var anonymous=f.Client();using var owner=await f.Login();
        using var other=await f.Login("acl-other-owner");
        using var reviewer=await f.Login("acl-reviewer");using var wrongReviewer=await f.Login("acl-other-reviewer");
        using var op=await f.Login("acl-operator");
        await Call(f,anonymous,Path+"/declare",HttpStatusCode.Unauthorized,f.Declare());
        await Call(f,reviewer,Path+"/declare",HttpStatusCode.Forbidden,f.Declare());
        await Call(f,op,Path+"/declare",HttpStatusCode.Forbidden,f.Declare());
        await Call(f,owner,Path+"/declare",HttpStatusCode.Forbidden,f.Declare(),csrf:false);
        await Call(f,owner,Path+"/declare",HttpStatusCode.BadRequest,f.Declare(false));
        await Call(f,owner,Path+"/declare?extra=1",HttpStatusCode.BadRequest,f.Declare());
        await Call(f,owner,Path+"/declare",HttpStatusCode.BadRequest,f.Declare().Replace("{","{\"declarationAcknowledged\":true,",StringComparison.Ordinal));
        await Call(f,owner,Path+"/declare",HttpStatusCode.BadRequest,f.Declare().Replace("{","{\"unknown\":1,",StringComparison.Ordinal));
        await Call(f,owner,Path+"/declare",HttpStatusCode.UnsupportedMediaType,f.Declare(),contentType:"text/plain");
        await Call(f,owner,Path+"/declare",HttpStatusCode.RequestEntityTooLarge,new string('x',1025));
        await f.AssertCounts(0,0);
        var id=Receipt(await Call(f,owner,Path+"/declare",HttpStatusCode.OK,f.Declare()),"DECLARED_AWAITING_REVIEW");
        await Call(f,owner,Path+"/declare",HttpStatusCode.Conflict,f.Declare());
        await Call(f,other,Path+"/inspect",HttpStatusCode.Unauthorized,f.Bind(id));
        await Call(f,owner,Path+"/review",HttpStatusCode.Forbidden,f.Review(id));
        await Call(f,wrongReviewer,Path+"/review",HttpStatusCode.Unauthorized,f.Review(id));
        await Call(f,reviewer,Path+"/review",HttpStatusCode.Conflict,f.Review(id).Replace(Rights,new string('C',64)));
        Assert.Equal(id,Receipt(await Call(f,owner,Path+"/inspect",HttpStatusCode.OK,f.Bind(id)),"DECLARED_AWAITING_REVIEW"));
        Assert.Equal(id,Receipt(await Call(f,reviewer,Path+"/review",HttpStatusCode.OK,f.Review(id)),"DECLARED_REVIEW_RECORDED"));
        await Call(f,reviewer,Path+"/review",HttpStatusCode.Conflict,f.Review(id));
        Assert.Equal(id,Receipt(await Call(f,owner,Path+"/inspect",HttpStatusCode.OK,f.Bind(id)),"DECLARED_REVIEW_RECORDED"));
        Assert.Equal(id,Receipt(await Call(f,owner,Path+"/revoke",HttpStatusCode.OK,f.Bind(id)),"REVOKED"));
        Assert.Equal(id,Receipt(await Call(f,owner,Path+"/inspect",HttpStatusCode.OK,f.Bind(id)),"REVOKED"));
        await Call(f,owner,Path+"/revoke",HttpStatusCode.Conflict,f.Bind(id));
        await f.AssertCounts(1,2);
    }

    [Fact]
    public async Task Revoked_cookie_and_changed_configuration_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=await Fixture.Start();
        using var owner=await f.Login();
        var id=Receipt(await Call(f,owner,Path+"/declare",HttpStatusCode.OK,f.Declare()),"DECLARED_AWAITING_REVIEW");
        await using(var db=f.Db())await db.UserSessions.Where(x=>x.UserId==f.Owner).ExecuteDeleteAsync();
        await Call(f,owner,Path+"/inspect",HttpStatusCode.Unauthorized,f.Bind(id));
        using var renewed=await f.Login();
        Assert.Equal(id,Receipt(await Call(f,renewed,Path+"/inspect",HttpStatusCode.OK,f.Bind(id)),"OWNER_UNAVAILABLE"));
        f.App.Configuration[Flag]="false";
        await Call(f,renewed,Path+"/revoke",HttpStatusCode.ServiceUnavailable,f.Bind(id));
        f.App.Configuration[Flag]="true";
        await Call(f,renewed,Path+"/revoke",HttpStatusCode.ServiceUnavailable,f.Bind(id));
        await f.AssertCounts(1,0);
    }
}
