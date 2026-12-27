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

public sealed class RacOrganizationDepartmentFenceHttpTests
{
    private const string Route="/api/admin/organization/departments";
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class ReadDelay:DbCommandInterceptor
    {
        public bool Armed;
        public bool Hit;
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken ct=default)
        {
            if(Armed&&command.CommandText.Contains("FROM [rac].[OrganizationDepartments]",StringComparison.Ordinal))
            {
                Armed=false;Hit=true;await Task.Delay(TimeSpan.FromSeconds(7),ct);
            }
            return result;
        }
    }
    private sealed class Fixture:IAsyncDisposable
    {
        readonly DbContextOptions<RacDbContext> options;
        readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public Guid OwnerId{get;}=Guid.NewGuid();
        public WebApplication App{get;}
        public Func<Task>? AfterAuthentication;
        public bool HookHit;
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app){this.options=options;App=app;}
        public RacDbContext Context()=>new(options);
        public HttpClient Client()=>new(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(App.Urls.Single())};
        public static async Task<Fixture> CreateAsync(ReadDelay? delay=null)
        {
            var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_DEPARTMENT_FENCE_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15}.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>{o.UseSqlServer(cs);if(delay is not null)o.AddInterceptors(delay);});
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();app.UseRacSecurity();var fixture=new Fixture(options,app);
            app.Use(async (HttpContext context,RequestDelegate next)=>{
                if(context.Request.Method=="GET"&&context.Request.Path.Value==Route&&fixture.AfterAuthentication is { } action)
                {
                    fixture.AfterAuthentication=null;
                    Assert.True(context.User.Identity?.IsAuthenticated);Assert.True(context.User.IsInRole(RacRoles.Administrator));
                    fixture.HookHit=true;await action();
                }
                await next(context);
            });
            app.MapRacAuthentication();app.MapRacAgentAuthentication();
            try
            {
                await using var db=fixture.Context();await db.Database.MigrateAsync();
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?fixture.OwnerId:Guid.NewGuid(),UserName=role,
                        NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,fixture.password);db.Users.Add(user);
                }
                await db.SaveChangesAsync();
                var store=new RacOrganizationDepartmentStore(new Factory(options));
                Assert.True(await store.CreateAsync("research","Private fixture research",["QUANTITATIVE_RESEARCH","MARKET_DISCOVERY"],default));
                Assert.True(await store.CreateAsync("future","Private fixture future",["FUTURE_ROLE"],default));
                Assert.True(await store.AssignAsync("daniel","research",null,default));
                await app.StartAsync();return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public async Task<HttpClient> LoginAsync(string role=RacRoles.Administrator)
        {
            var client=Client();client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            using var login=await client.PostAsJsonAsync("/api/auth/login",new{UserName=role,Password=password});
            Assert.Equal(HttpStatusCode.OK,login.StatusCode);return client;
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=Context();await db.Database.EnsureDeletedAsync();}
        }
    }
    private static async Task Denied(HttpResponseMessage response,HttpStatusCode expected)
    {
        Assert.Equal(expected,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(string.IsNullOrWhiteSpace(await response.Content.ReadAsStringAsync()));
    }
    private static async Task Unchanged(Fixture fixture,int departments=2)
    {
        await using var db=fixture.Context();
        Assert.Equal(departments,await db.OrganizationDepartments.CountAsync());
        Assert.Equal(1,await db.OrganizationDepartmentAssignments.CountAsync());Assert.Equal(3,await db.OrganizationDepartmentEvents.CountAsync());
        Assert.Equal(21,await db.OrganizationMembers.CountAsync());
        Assert.Equal("rebeca",(await db.OrganizationMembers.SingleAsync(x=>x.Id=="daniel")).ReportsTo);
        Assert.False(await db.AgentCredentials.AnyAsync());Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
    }

    [Theory]
    [InlineData("revoke")]
    [InlineData("replace")]
    [InlineData("downgrade")]
    [InlineData("disable")]
    public async Task Department_metadata_cannot_publish_after_cookie_owner_session_becomes_invalid(string fault)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync();
        fixture.AfterAuthentication=async()=>{
            await using var db=fixture.Context();
            if(fault is "revoke" or "replace")
            {
                await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
                if(fault=="replace")
                {
                    db.UserSessions.Add(new RacUserSession{Id=Guid.NewGuid(),UserId=fixture.OwnerId,ExpiresUtc=DateTimeOffset.UtcNow.AddHours(1)});
                    await db.SaveChangesAsync();
                }
            }
            else
            {
                var user=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);
                if(fault=="disable")user.Enabled=false;else user.Role=RacRoles.Operator;
                await db.SaveChangesAsync();
            }
        };
        using var reply=await owner.GetAsync(Route);
        Assert.True(fixture.HookHit);await Denied(reply,HttpStatusCode.Forbidden);await Unchanged(fixture);
    }

    [Fact]
    public async Task Department_metadata_cannot_publish_if_owner_expires_during_read()
    {
        if(!OperatingSystem.IsWindows())return;
        var delay=new ReadDelay();await using var fixture=await Fixture.CreateAsync(delay);using var owner=await fixture.LoginAsync();
        await using(var db=fixture.Context())
        {
            var session=await db.UserSessions.SingleAsync(x=>x.UserId==fixture.OwnerId);
            session.ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(5);await db.SaveChangesAsync();
        }
        delay.Armed=true;using var reply=await owner.GetAsync(Route);
        Assert.True(delay.Hit);await Denied(reply,HttpStatusCode.Forbidden);await Unchanged(fixture);
    }

    [Theory]
    [InlineData("duplicate-role")]
    [InlineData("noncanonical-role")]
    [InlineData("oversized-roles")]
    [InlineData("malformed-roles")]
    [InlineData("control-name")]
    [InlineData("inactive-occupied")]
    [InlineData("role-mismatch")]
    [InlineData("department-cap")]
    [InlineData("role-json-total-cap")]
    [InlineData("department-alias")]
    public async Task Inconsistent_or_unbounded_department_metadata_is_generic_503(string fault)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync();
        await using(var db=fixture.Context())
        {
            var department=await db.OrganizationDepartments.SingleAsync(x=>x.Id=="research");
            switch(fault)
            {
                case "duplicate-role":department.RolesJson="[\"MARKET_DISCOVERY\",\"MARKET_DISCOVERY\"]";break;
                case "noncanonical-role":department.RolesJson="[\"market_discovery\"]";break;
                case "oversized-roles":department.RolesJson=JsonSerializer.Serialize(new[]{new string('X',40000)});break;
                case "malformed-roles":department.RolesJson="[";break;
                case "control-name":department.Name="Private\u0001name";break;
                case "inactive-occupied":department.Active=false;break;
                case "role-mismatch":department.RolesJson="[\"AUDIT\"]";break;
                case "role-json-total-cap":
                    var roles=JsonSerializer.Serialize(Enumerable.Range(0,256).Select(i=>"ROLE_"+i.ToString("D3")+new string('X',72)));
                    db.OrganizationDepartments.AddRange(Enumerable.Range(0,7).Select(i=>new RacOrganizationDepartment{
                        Id="roles-"+i.ToString("D3"),Name="Synthetic roles",RolesJson=roles}));
                    break;
                case "department-alias":
                    var assignment=await db.OrganizationDepartmentAssignments.SingleAsync();
                    assignment.DepartmentId="Research";await db.SaveChangesAsync();
                    var persisted=await db.OrganizationDepartmentAssignments.AsNoTracking().Select(x=>x.DepartmentId).SingleAsync();
                    Console.WriteLine("FIXTURE_ALIAS_TRACKED_SAVE="+persisted);
                    // SQL Server's case-insensitive FK value comparer can ignore
                    // a casing-only assignment. Inject the actual corrupt alias
                    // with a parameterized UPDATE only in this test database.
                    if(persisted=="research")
                    {
                        var count=await db.Database.ExecuteSqlInterpolatedAsync(
                            $"UPDATE [rac].[OrganizationDepartmentAssignments] SET [DepartmentId]={"Research"} WHERE [MemberId]={"daniel"}");
                        Assert.Equal(1,count);
                    }
                    Assert.Equal("Research",await db.OrganizationDepartmentAssignments.AsNoTracking()
                        .Select(x=>x.DepartmentId).SingleAsync());
                    db.ChangeTracker.Clear();break;
                case "department-cap":
                    db.OrganizationDepartments.AddRange(Enumerable.Range(0,499).Select(i=>new RacOrganizationDepartment{
                        Id="extra-"+i.ToString("D3"),Name="Synthetic Extra",RolesJson="[\"AUDIT\"]"}));
                    break;
                default:throw new ArgumentOutOfRangeException(nameof(fault));
            }
            await db.SaveChangesAsync();
        }
        using var reply=await owner.GetAsync(Route);await Denied(reply,HttpStatusCode.ServiceUnavailable);
        await Unchanged(fixture,fault=="department-cap"?501:fault=="role-json-total-cap"?9:2);
    }

    [Fact]
    public async Task Current_owner_retains_exact_metadata_contract_and_no_mutation()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using(var anonymous=fixture.Client())using(var reply=await anonymous.GetAsync(Route))Assert.Equal(HttpStatusCode.Unauthorized,reply.StatusCode);
        foreach(var role in new[]{RacRoles.Operator,RacRoles.RiskReviewer})
        {
            using var denied=await fixture.LoginAsync(role);using var reply=await denied.GetAsync(Route);
            Assert.Equal(HttpStatusCode.Forbidden,reply.StatusCode);
        }
        using var owner=await fixture.LoginAsync();using var response=await owner.GetAsync(Route);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var root=doc.RootElement;
        Assert.Equal(new[]{"departments","registrationAuthorized","tradingAuthorized"},root.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.False(root.GetProperty("registrationAuthorized").GetBoolean());Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
        var departments=root.GetProperty("departments").EnumerateArray().ToArray();Assert.Equal(2,departments.Length);
        foreach(var view in departments)
        {
            Assert.Equal(new[]{"department","memberIds"},view.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(new[]{"active","essential","id","name","roles"},view.GetProperty("department").EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal).ToArray());
        }
        var research=Assert.Single(departments,x=>x.GetProperty("department").GetProperty("id").GetString()=="research");
        Assert.Equal(new[]{"MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"},research.GetProperty("department").GetProperty("roles").EnumerateArray().Select(x=>x.GetString()!).ToArray());
        Assert.Equal("daniel",Assert.Single(research.GetProperty("memberIds").EnumerateArray()).GetString());
        Assert.Empty(Assert.Single(departments,x=>x.GetProperty("department").GetProperty("id").GetString()=="future").GetProperty("memberIds").EnumerateArray());
        await Unchanged(fixture);
    }

    [Fact]
    public async Task Assignment_population_limit_does_not_publish_a_partial_roster()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync();
        await using(var db=fixture.Context())
        {
            var members=Enumerable.Range(0,500).Select(i=>new RacOrganizationMember{
                Id="virtual-dept-"+i.ToString("D3"),Name="Synthetic member",Role="MARKET_DISCOVERY",ReportsTo="rebeca",
                State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow}).ToArray();
            db.OrganizationMembers.AddRange(members);await db.SaveChangesAsync();
            db.OrganizationDepartmentAssignments.AddRange(members.Select(m=>new RacOrganizationDepartmentAssignment{
                MemberId=m.Id,DepartmentId="research"}));await db.SaveChangesAsync();
        }
        using var reply=await owner.GetAsync(Route);await Denied(reply,HttpStatusCode.ServiceUnavailable);
        await using var check=fixture.Context();
        Assert.Equal(521,await check.OrganizationMembers.CountAsync());Assert.Equal(501,await check.OrganizationDepartmentAssignments.CountAsync());
        Assert.Equal(3,await check.OrganizationDepartmentEvents.CountAsync());
        Assert.False(await check.Orders.AnyAsync());Assert.False(await check.TestnetOrders.AnyAsync());
    }

    [Fact]
    public async Task Inactive_empty_department_and_historical_member_state_remain_metadata_only()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();using var owner=await fixture.LoginAsync();
        await using(var db=fixture.Context())
        {
            (await db.OrganizationDepartments.SingleAsync(x=>x.Id=="future")).Active=false;
            (await db.OrganizationMembers.SingleAsync(x=>x.Id=="daniel")).State="DRAINING";
            await db.SaveChangesAsync();
        }
        using var response=await owner.GetAsync(Route);Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var root=body.RootElement;
        var future=Assert.Single(root.GetProperty("departments").EnumerateArray(),x=>x.GetProperty("department").GetProperty("id").GetString()=="future");
        Assert.False(future.GetProperty("department").GetProperty("active").GetBoolean());Assert.Empty(future.GetProperty("memberIds").EnumerateArray());
        Assert.False(root.GetProperty("registrationAuthorized").GetBoolean());Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
        await Unchanged(fixture);
    }
}
