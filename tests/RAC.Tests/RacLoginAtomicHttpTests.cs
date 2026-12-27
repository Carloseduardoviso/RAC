using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

// Real HTTP authentication, only the explicit disposable SQL LocalDB fixture.
public sealed class RacLoginAtomicHttpTests
{
    private const string Prefix="RAC_LOGIN_ATOMIC_TEST_";
    private const string Password="synthetic-atomic-fixture-123!";
    private const string UserName="fixture-owner";
    private sealed class InsertionFault:SaveChangesInterceptor
    {
        public bool Enabled;
        public bool Seen;
        public bool TransactionSeen;
        public bool AfterInsert;
        private bool insertionPending;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result,CancellationToken cancellationToken=default)
        {
            if(Enabled&&eventData.Context!.ChangeTracker.Entries<RacUserSession>().Any(e=>e.State==EntityState.Added))
            {
                Seen=true;
                TransactionSeen=eventData.Context.Database.CurrentTransaction is not null;
                if(!AfterInsert)throw new InvalidOperationException("Synthetic session insert failure");
                insertionPending=true;
            }
            return base.SavingChangesAsync(eventData,result,cancellationToken);
        }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,int result,
            CancellationToken cancellationToken=default)
        {
            if(Enabled&&AfterInsert&&insertionPending)
            {
                insertionPending=false;
                Assert.True(result>0);
                throw new InvalidOperationException("Synthetic failure after SQL session insert");
            }
            return base.SavedChangesAsync(eventData,result,cancellationToken);
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string name=Prefix+Guid.NewGuid().ToString("N");
        private readonly DbContextOptions<RacDbContext> options;
        private bool reserved;
        public readonly InsertionFault Fault=new();
        public Guid UserId{get;private set;}
        public Guid ExpiredSession{get;}=Guid.NewGuid();
        public string InitialHash{get;private set;}="";
        public Fixture()
        {
            var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=name,
                IntegratedSecurity=true,Encrypt=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15};
            options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs.ConnectionString).AddInterceptors(Fault).Options;
        }
        public RacDbContext Context()=>new(options);
        private void RequireConnection(RacDbContext db)
        {
            var cs=new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            Assert.Equal(@"(localdb)\MSSQLLocalDB",cs.DataSource);
            Assert.Equal(name,cs.InitialCatalog);
            Assert.StartsWith(Prefix,name);
            Assert.True(Guid.TryParseExact(name[Prefix.Length..],"N",out var id)&&id!=Guid.Empty);
            Assert.True(cs.IntegratedSecurity);Assert.False(cs.Pooling);
        }
        private async Task RequireIdentity(RacDbContext db)
        {
            RequireConnection(db);
            Assert.Equal(name,await db.Database.SqlQueryRaw<string>("SELECT DB_NAME() AS Value").SingleAsync());
        }
        public async Task SeedAsync(int failed=2)
        {
            await using var db=Context();RequireConnection(db);
            Assert.False(await db.Database.CanConnectAsync());reserved=true;
            await db.Database.MigrateAsync();await RequireIdentity(db);
            var user=new RacUser{Id=Guid.NewGuid(),UserName=UserName,NormalizedUserName=UserName.ToUpperInvariant(),
                Enabled=true,Role=RacRoles.Administrator,FailedLogins=failed,PasswordHash=""};
            user.PasswordHash=new PasswordHasher<RacUser>(Options.Create(new PasswordHasherOptions{IterationCount=1000}))
                .HashPassword(user,Password);
            InitialHash=user.PasswordHash;UserId=user.Id;
            db.Users.Add(user);
            db.UserSessions.Add(new RacUserSession{Id=ExpiredSession,UserId=UserId,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(-1)});
            await db.SaveChangesAsync();
        }
        public async Task<WebApplication> Start()
        {
            var b=WebApplication.CreateBuilder();
            b.WebHost.UseUrls("http://127.0.0.1:0");
            b.Services.AddSingleton<IDbContextFactory<RacDbContext>>(new Factory(options));
            b.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            b.Services.AddRacAuthentication(true);
            var app=b.Build();app.UseRacSecurity();app.MapRacAuthentication();
            try{await app.StartAsync();return app;}catch{await app.DisposeAsync();throw;}
        }
        public async ValueTask DisposeAsync()
        {
            if(!reserved)return;Fault.Enabled=false;
            await using var db=Context();RequireConnection(db);
            if(await db.Database.CanConnectAsync()){await RequireIdentity(db);await db.Database.EnsureDeletedAsync();}
        }
    }

    private static HttpClient Client(WebApplication app)=>new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false})
        {BaseAddress=new Uri(app.Urls.Single())};
    private static async Task<HttpResponseMessage> Login(HttpClient client,string password=Password,bool csrf=true)
    {
        using var request=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login"){Content=JsonContent.Create(new RacLoginRequest(UserName,password))};
        if(csrf)request.Headers.Add(RacAuthentication.CsrfHeader,"1");
        return await client.SendAsync(request);
    }
    private static async Task<HttpStatusCode> Me(HttpClient client,string cookie)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,"/api/auth/me");request.Headers.Add("Cookie",cookie);
        using var result=await client.SendAsync(request);return result.StatusCode;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Session_insert_failure_rolls_back_successful_login_updates_and_expired_session_cleanup(bool afterInsert)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=new Fixture();await fixture.SeedAsync();
        await using var app=await fixture.Start();using var client=Client(app);
        try
        {
            fixture.Fault.AfterInsert=afterInsert;fixture.Fault.Enabled=true;
            using(var failed=await Login(client))
            {
                Assert.Equal(HttpStatusCode.InternalServerError,failed.StatusCode);
                Assert.False(failed.Headers.Contains("Set-Cookie"));
            }
            Assert.True(fixture.Fault.Seen);
            await using(var inspect=fixture.Context())
            {
                var user=await inspect.Users.SingleAsync();
                Assert.Equal(2,user.FailedLogins);
                Assert.Equal(fixture.InitialHash,user.PasswordHash);
                Assert.Equal(fixture.ExpiredSession,(await inspect.UserSessions.SingleAsync()).Id);
            }
            Assert.True(fixture.Fault.TransactionSeen);
            fixture.Fault.Enabled=false;
            using var success=await Login(client);
            Assert.Equal(HttpStatusCode.OK,success.StatusCode);
            var cookie=Assert.Single(success.Headers.GetValues("Set-Cookie")).Split(';')[0];
            Assert.StartsWith("RAC.Session=",cookie);
            Assert.Equal(HttpStatusCode.OK,await Me(client,cookie));
            await using(var inspect=fixture.Context())
            {
                var user=await inspect.Users.SingleAsync();
                Assert.Equal(0,user.FailedLogins);Assert.Null(user.LockedUntilUtc);
                Assert.NotEqual(fixture.InitialHash,user.PasswordHash);
                var session=await inspect.UserSessions.SingleAsync();
                Assert.NotEqual(fixture.ExpiredSession,session.Id);
                Assert.Equal(fixture.UserId,session.UserId);
            }
        }
        finally{await app.StopAsync();}
    }

    [Fact]
    public async Task Lockout_through_real_http_remains_durable_and_csrf_fails_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=new Fixture();await fixture.SeedAsync(failed:0);
        await using(var app=await fixture.Start())
        {
            using var client=Client(app);
            try
            {
                using(var rejected=await Login(client,csrf:false))Assert.Equal(HttpStatusCode.Forbidden,rejected.StatusCode);
                for(var i=0;i<5;i++)
                {
                    using var rejected=await Login(client,"wrong-synthetic-password");
                    Assert.Equal(HttpStatusCode.Unauthorized,rejected.StatusCode);
                    Assert.False(rejected.Headers.Contains("Set-Cookie"));
                }
                await using var inspect=fixture.Context();
                var user=await inspect.Users.SingleAsync();
                Assert.Equal(0,user.FailedLogins);
                Assert.True(user.LockedUntilUtc>DateTimeOffset.UtcNow.AddMinutes(13));
                Assert.True(user.LockedUntilUtc<=DateTimeOffset.UtcNow.AddMinutes(15));
                Assert.Equal(fixture.ExpiredSession,(await inspect.UserSessions.SingleAsync()).Id);
            }
            finally{await app.StopAsync();}
        }
        await using(var restarted=await fixture.Start())
        {
            using var client=Client(restarted);
            try
            {
                using(var locked=await Login(client))
                {
                    Assert.Equal(HttpStatusCode.Unauthorized,locked.StatusCode);
                    Assert.False(locked.Headers.Contains("Set-Cookie"));
                }
                await using(var inspect=fixture.Context())
                {
                    var user=await inspect.Users.SingleAsync();
                    user.LockedUntilUtc=DateTimeOffset.UtcNow.AddSeconds(-1);
                    await inspect.SaveChangesAsync();
                }
                using var success=await Login(client);
                Assert.Equal(HttpStatusCode.OK,success.StatusCode);
                var cookie=Assert.Single(success.Headers.GetValues("Set-Cookie")).Split(';')[0];
                Assert.Equal(HttpStatusCode.OK,await Me(client,cookie));
                await using var final=fixture.Context();
                var active=await final.Users.SingleAsync();
                Assert.Equal(0,active.FailedLogins);Assert.Null(active.LockedUntilUtc);
                Assert.NotEqual(fixture.ExpiredSession,(await final.UserSessions.SingleAsync()).Id);
            }
            finally{await restarted.StopAsync();}
        }
    }
}