using System.Net;
using System.Net.Http.Json;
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

public sealed class RacBrainDepartmentGraphReceiptHttpTests
{
    private const string Path="/api/admin/brain/department-graph-receipt";
    private const string Request=Path+"?departmentId=research-a&limit=20";
    private const string Earlier="20261222200000_InstrumentArchive";
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,Guid ownerId)
        {this.options=options;App=app;OwnerId=ownerId;}
        public RacDbContext Context()=>new(options);
        public RacOrganizationDepartmentStore Store()=>new(App.Services.GetRequiredService<IDbContextFactory<RacDbContext>>());

        public static async Task<Fixture> CreateAsync(bool latest=true)
        {
            var cs=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_BRAIN_RECEIPT_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();app.UseRacSecurity();app.MapRacAuthentication();app.MapRacAgentAuthentication();
            var owner=Guid.NewGuid();var fixture=new Fixture(options,app,owner);
            try
            {
                await using var db=new RacDbContext(options);
                if(latest)await db.Database.MigrateAsync();else await db.GetService<IMigrator>().MigrateAsync(Earlier);
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?owner:Guid.NewGuid(),
                        UserName=role,NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,fixture.password);
                    db.Users.Add(user);
                }
                await db.SaveChangesAsync();await app.StartAsync();return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public HttpClient Client()=>new(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false})
            {BaseAddress=new Uri(App.Urls.Single())};
        public async Task<HttpClient> LoginAsync(string role)
        {
            var client=Client();using var login=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login");
            login.Headers.Add(RacAuthentication.CsrfHeader,"1");login.Content=JsonContent.Create(new{UserName=role,Password=password});
            using var response=await client.SendAsync(login);Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            return client;
        }
        public async Task SeedAsync(bool twoMembers=false)
        {
            var store=Store();
            await store.CreateAsync("research-a","synthetic-private-label",["MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"],default);
            await store.AssignAsync("daniel","research-a",null,default);
            await store.CreateAsync("research-b","other-synthetic-label",["QUANTITATIVE_RESEARCH"],default);
            await store.AssignAsync("gabriel",twoMembers?"research-a":"research-b",null,default);
            await store.CreateAsync("inactive","synthetic inactive",["MARKET_DISCOVERY"],default);await store.DeactivateAsync("inactive",default);
        }
        public async Task<int> CountAsync()
        {
            await using var db=Context();
            return await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM rac.BrainDepartmentGraphReceipts").SingleAsync();
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally
            {
                await App.DisposeAsync();await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();
            }
        }
    }

    private static async Task<JsonElement> Call(HttpClient client,HttpMethod method,string target,HttpStatusCode status,
        string[]? csrf=null,string? body=null)
    {
        var absolute=client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target;
        using var request=new HttpRequestMessage(method,new Uri(absolute,new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        if(csrf is not null)request.Headers.TryAddWithoutValidation(RacAuthentication.CsrfHeader,csrf);
        if(body is not null)request.Content=new StringContent(body,Encoding.UTF8,"application/json");
        using var response=await client.SendAsync(request);
        Assert.Equal(status,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var text=await response.Content.ReadAsStringAsync();
        if(status!=HttpStatusCode.OK){Assert.True(string.IsNullOrWhiteSpace(text));return default;}
        using var doc=JsonDocument.Parse(text);return doc.RootElement.Clone();
    }

    private static void Exact(JsonElement value,params string[] keys)=>
        Assert.Equal(keys.OrderBy(x=>x,StringComparer.Ordinal),value.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
    private static JsonElement Check(JsonElement result,string status,int memberCount,bool changed)
    {
        Exact(result,"scope","status","current","receipt","receiptChanged","authorizationVerified","originContentVerified","executionAuthorized","tradingAuthorized");
        Assert.Equal("DEPARTMENT",result.GetProperty("scope").GetProperty("kind").GetString());
        Assert.Equal(status,result.GetProperty("status").GetString());Assert.Equal(changed,result.GetProperty("receiptChanged").GetBoolean());
        foreach(var flag in new[]{"authorizationVerified","originContentVerified","executionAuthorized","tradingAuthorized"})Assert.False(result.GetProperty(flag).GetBoolean());
        var current=result.GetProperty("current");Exact(current,"originSha256","memberCount","observedUtc");
        Assert.Matches("^[0-9A-F]{64}$",current.GetProperty("originSha256").GetString()!);
        Assert.Equal(memberCount,current.GetProperty("memberCount").GetInt32());Assert.Equal(TimeSpan.Zero,current.GetProperty("observedUtc").GetDateTimeOffset().Offset);
        var receipt=result.GetProperty("receipt");
        if(status=="NO_RECEIPT")Assert.Equal(JsonValueKind.Null,receipt.ValueKind);
        else
        {
            Exact(receipt,"originSha256","memberCount","observedUtc");
            Assert.Matches("^[0-9A-F]{64}$",receipt.GetProperty("originSha256").GetString()!);
            Assert.Equal(TimeSpan.Zero,receipt.GetProperty("observedUtc").GetDateTimeOffset().Offset);
            Assert.True(receipt.GetProperty("observedUtc").GetDateTimeOffset()<=current.GetProperty("observedUtc").GetDateTimeOffset());
            if(status=="MATCH")
            {
                Assert.Equal(current.GetProperty("originSha256").GetString(),receipt.GetProperty("originSha256").GetString());
                Assert.Equal(memberCount,receipt.GetProperty("memberCount").GetInt32());
            }
            else Assert.NotEqual(current.GetProperty("originSha256").GetString(),receipt.GetProperty("originSha256").GetString());
        }
        foreach(var forbidden in new[]{"daniel","gabriel","synthetic-private-label","MARKET_DISCOVERY","memberIds","PasswordHash","sessionId"})
            Assert.DoesNotContain(forbidden,result.GetRawText(),StringComparison.OrdinalIgnoreCase);
        return receipt;
    }

    [Fact]
    public async Task Capture_is_idempotent_and_latest_comparison_detects_scoped_change_without_member_history()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        Check(await Call(owner,HttpMethod.Get,Request,HttpStatusCode.OK),"NO_RECEIPT",1,false);
        Assert.Equal(0,await fixture.CountAsync());
        var first=Check(await Call(owner,HttpMethod.Post,Request,HttpStatusCode.OK,["1"]),"MATCH",1,true);
        var replay=Check(await Call(owner,HttpMethod.Post,Request,HttpStatusCode.OK,["1"]),"MATCH",1,false);
        Assert.Equal(first.GetRawText(),replay.GetRawText());
        var read=Check(await Call(owner,HttpMethod.Get,Request,HttpStatusCode.OK),"MATCH",1,false);
        Assert.Equal(first.GetRawText(),read.GetRawText());
        using(var response=await owner.GetAsync("/api/admin/brain/department-graph?departmentId=research-a&limit=20"))
        {
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            using var graph=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(first.GetProperty("originSha256").GetString(),graph.RootElement.GetProperty("nodes")[0].GetProperty("provenance")[0].GetProperty("originSha256").GetString());
        }
        Check(await Call(owner,HttpMethod.Get,Path+"?departmentId=research-b&limit=20",HttpStatusCode.OK),"NO_RECEIPT",1,false);
        await fixture.Store().AssignAsync("gabriel","research-a","research-b",default);
        var old=Check(await Call(owner,HttpMethod.Get,Request,HttpStatusCode.OK),"CHANGED",2,false);
        Assert.Equal(first.GetRawText(),old.GetRawText());Assert.Equal(1,await fixture.CountAsync());
        var next=Check(await Call(owner,HttpMethod.Post,Request,HttpStatusCode.OK,["1"]),"MATCH",2,true);
        Assert.NotEqual(first.GetProperty("originSha256").GetString(),next.GetProperty("originSha256").GetString());
        Assert.Equal(1,await fixture.CountAsync());
        await using var db=fixture.Context();Assert.Equal(2,await db.OrganizationDepartmentAssignments.CountAsync());
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Auth_csrf_literal_query_scope_and_capacity_rejected_without_receipts()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync(twoMembers:true);
        using var anonymous=fixture.Client();await Call(anonymous,HttpMethod.Get,Request,HttpStatusCode.Unauthorized);
        using var op=await fixture.LoginAsync(RacRoles.Operator);await Call(op,HttpMethod.Get,Request,HttpStatusCode.Forbidden);
        using var risk=await fixture.LoginAsync(RacRoles.RiskReviewer);await Call(risk,HttpMethod.Post,Request,HttpStatusCode.Forbidden,["1"]);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Call(owner,HttpMethod.Post,Request,HttpStatusCode.Forbidden);
        await Call(owner,HttpMethod.Post,Request,HttpStatusCode.Forbidden,["1","1"]);
        foreach(var target in new[]{Path,Path+"?departmentId=research-a",Path+"?limit=20&departmentId=research-a",Path+"?departmentId=Research-a&limit=20",
            Path+"?departmentId=research%2da&limit=20",Path+"?departmentId=research-a&limit=501",Path+"?departmentId=research-a&limit=01",
            Request+"&extra=1",Request+"&departmentId=research-b",Request.Replace("/api","/API")})
            await Call(owner,HttpMethod.Post,target,HttpStatusCode.BadRequest,["1"]);
        await Call(owner,HttpMethod.Post,Request,HttpStatusCode.BadRequest,["1"],"{}");
        await Call(owner,HttpMethod.Post,Path+"?departmentId=unknown&limit=20",HttpStatusCode.Forbidden,["1"]);
        await Call(owner,HttpMethod.Get,Path+"?departmentId=inactive&limit=20",HttpStatusCode.Forbidden);
        await Call(owner,HttpMethod.Post,Path+"?departmentId=research-a&limit=1",HttpStatusCode.ServiceUnavailable,["1"]);
        await Call(owner,HttpMethod.Get,Path+"?departmentId=research-a&limit=1",HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0,await fixture.CountAsync());
    }

    [Fact]
    public async Task Concurrent_capture_creates_one_receipt_and_second_observation_reuses_it()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var results=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>Call(owner,HttpMethod.Post,Request,HttpStatusCode.OK,["1"])));
        Assert.Single(results,x=>x.GetProperty("receiptChanged").GetBoolean());
        var receipts=results.Select(r=>Check(r,"MATCH",1,r.GetProperty("receiptChanged").GetBoolean()).GetRawText()).ToArray();
        Assert.Equal(receipts[0],receipts[1]);Assert.Equal(1,await fixture.CountAsync());
    }

    [Fact]
    public async Task Schema_absent_and_sql_fault_fail_closed_and_old_graph_endpoint_unaffected()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync(latest:false);await fixture.SeedAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        await Call(owner,HttpMethod.Get,Request,HttpStatusCode.ServiceUnavailable);
        await Call(owner,HttpMethod.Post,Request,HttpStatusCode.ServiceUnavailable,["1"]);
        using(var graph=await owner.GetAsync("/api/admin/brain/department-graph?departmentId=research-a&limit=20"))
            Assert.Equal(HttpStatusCode.OK,graph.StatusCode);
        await using(var db=fixture.Context())await db.Database.MigrateAsync();
        Check(await Call(owner,HttpMethod.Post,Request,HttpStatusCode.OK,["1"]),"MATCH",1,true);
        await using(var db=fixture.Context())await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.BrainDepartmentGraphReceipts");
        await Call(owner,HttpMethod.Get,Request,HttpStatusCode.ServiceUnavailable);
        await Call(owner,HttpMethod.Post,Request,HttpStatusCode.ServiceUnavailable,["1"]);
    }

    [Fact]
    public async Task Revoked_or_downgraded_owner_cannot_retrieve_or_capture_receipt()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            Check(await Call(owner,HttpMethod.Post,Request,HttpStatusCode.OK,["1"]),"MATCH",1,true);
            await using(var db=fixture.Context())await db.UserSessions.Where(s=>s.UserId==fixture.OwnerId).ExecuteDeleteAsync();
            await Call(owner,HttpMethod.Get,Request,HttpStatusCode.Unauthorized);
            await Call(owner,HttpMethod.Post,Request,HttpStatusCode.Unauthorized,["1"]);
        }
        using(var owner=await fixture.LoginAsync(RacRoles.Administrator))
        {
            await using(var db=fixture.Context())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);user.Role=RacRoles.Operator;await db.SaveChangesAsync();
            }
            await Call(owner,HttpMethod.Get,Request,HttpStatusCode.Unauthorized);
            await Call(owner,HttpMethod.Post,Request,HttpStatusCode.Unauthorized,["1"]);
        }
        Assert.Equal(1,await fixture.CountAsync());
    }

    [Fact]
    public async Task Storage_is_bounded_and_schema_contains_no_members_or_free_content()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        Check(await Call(owner,HttpMethod.Get,Request,HttpStatusCode.OK),"NO_RECEIPT",1,false);
        await using(var db=fixture.Context())
        {
            var columns=await db.Database.SqlQueryRaw<string>("SELECT COLUMN_NAME AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA='rac' AND TABLE_NAME='BrainDepartmentGraphReceipts'").ToArrayAsync();
            Assert.Equal(new[]{"DepartmentId","MemberCount","ObservedUtc","OriginSha256"},columns.OrderBy(x=>x,StringComparer.Ordinal));
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @i int=0;
                WHILE @i<500 BEGIN
                    DECLARE @id nvarchar(80)=CONCAT('fixture-', @i);
                    INSERT rac.OrganizationDepartments(Id,Name,RolesJson,Active,Essential) VALUES(@id,'synthetic','["MARKET_DISCOVERY"]',1,0);
                    INSERT rac.BrainDepartmentGraphReceipts(DepartmentId,OriginSha256,MemberCount,ObservedUtc)
                        VALUES(@id,REPLICATE('A',64),0,TODATETIMEOFFSET(SYSUTCDATETIME(),'+00:00'));
                    SET @i=@i+1;
                END
                """);
        }
        Assert.Equal(500,await fixture.CountAsync());
        await Call(owner,HttpMethod.Post,Request,HttpStatusCode.ServiceUnavailable,["1"]);
        Check(await Call(owner,HttpMethod.Get,Request,HttpStatusCode.OK),"NO_RECEIPT",1,false);
        Assert.Equal(500,await fixture.CountAsync());
        Check(await Call(owner,HttpMethod.Post,Path+"?departmentId=fixture-0&limit=1",HttpStatusCode.OK,["1"]),"MATCH",0,true);
        Assert.Equal(500,await fixture.CountAsync());
    }

    [Fact]
    public async Task Migration_is_additive_exact_schema_and_nonempty_downgrade_is_refused()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();await fixture.SeedAsync();
        await using(var db=fixture.Context())
        {
            const string adoption="20261223030000_BrainDepartmentGraphReceipt";
            Assert.Contains(adoption,db.Database.GetMigrations());Assert.False(db.Database.HasPendingModelChanges());
            var migrator=db.GetService<IMigrator>();
            var script=migrator.GenerateScript(Earlier,adoption);
            Assert.Contains("CREATE TABLE [rac].[BrainDepartmentGraphReceipts]",script);
            Assert.Contains("CK_BrainDepartmentGraphReceipts_Digest",script);
            Assert.Contains("CK_BrainDepartmentGraphReceipts_Count",script);
            Assert.Contains("CK_BrainDepartmentGraphReceipts_UTC",script);
            Assert.DoesNotContain("GRANT ",script,StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ALTER ROLE",script,StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DROP TABLE",script,StringComparison.OrdinalIgnoreCase);
            var down=migrator.GenerateScript(adoption,Earlier);
            Assert.Contains("TABLOCKX,HOLDLOCK",down,StringComparison.OrdinalIgnoreCase);
            Assert.Contains("THROW 51042",down,StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DROP SCHEMA",down,StringComparison.OrdinalIgnoreCase);
            foreach(var sql in new[]{
                "INSERT rac.BrainDepartmentGraphReceipts VALUES(N'research-a',REPLICATE('A',64),501,TODATETIMEOFFSET(SYSUTCDATETIME(),'+00:00'))",
                "INSERT rac.BrainDepartmentGraphReceipts VALUES(N'research-a',REPLICATE('a',64),1,TODATETIMEOFFSET(SYSUTCDATETIME(),'+00:00'))",
                "INSERT rac.BrainDepartmentGraphReceipts VALUES(N'research-a',REPLICATE('A',64),1,TODATETIMEOFFSET(SYSUTCDATETIME(),'+01:00'))"})
            {
                var error=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql));
                Assert.Equal(547,error.Number);
            }
            Assert.Equal(0,await fixture.CountAsync());
            await migrator.MigrateAsync(Earlier);
            Assert.DoesNotContain(adoption,await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(2,await db.OrganizationDepartmentAssignments.CountAsync());
            await migrator.MigrateAsync(adoption);
        }
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        Check(await Call(owner,HttpMethod.Post,Request,HttpStatusCode.OK,["1"]),"MATCH",1,true);
        await using(var db=fixture.Context())
        {
            var error=await Assert.ThrowsAsync<SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(Earlier));
            Assert.Equal(51042,error.Number);
            Assert.Contains("20261223030000_BrainDepartmentGraphReceipt",await db.Database.GetAppliedMigrationsAsync());
        }
        Assert.Equal(1,await fixture.CountAsync());
        Check(await Call(owner,HttpMethod.Get,Request,HttpStatusCode.OK),"MATCH",1,false);
    }
}
