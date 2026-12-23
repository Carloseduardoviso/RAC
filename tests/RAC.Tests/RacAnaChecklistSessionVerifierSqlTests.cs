using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAnaChecklistSessionVerifierSqlTests
{
    private const string Migration="20261222132256_RacUserSessions";
    private const string DbPrefix="RAC_ANA_SESSION_FENCE_TEST_";
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        public RacUser Owner{get;}=User("fixture-owner");
        public RacUser Other{get;}=User("fixture-other");
        public Guid Session{get;}=Guid.NewGuid();
        public Guid OtherSession{get;}=Guid.NewGuid();
        public DateTimeOffset Expiry{get;}=DateTimeOffset.UtcNow.AddHours(1);
        public Fixture()
        {
            var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",
                InitialCatalog=DbPrefix+Guid.NewGuid().ToString("N"),IntegratedSecurity=true,
                Pooling=false,ConnectTimeout=15,TrustServerCertificate=true};
            options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs.ConnectionString).Options;
        }
        public RacDbContext Context()=>new(options);
        public ServiceProvider CreateProvider()
        {
            var services=new ServiceCollection();
            services.AddSingleton<IDbContextFactory<RacDbContext>>(new Factory(options));
            var cfg=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["Specialists:AnaAdvisory:LocalChecklist:Enabled"]="true",
                ["Specialists:AnaAdvisory:LocalChecklist:Endpoint"]="http://127.0.0.1:1",
                ["Specialists:AnaAdvisory:LocalChecklist:Model"]="fixture:1b",
                ["Specialists:AnaAdvisory:LocalChecklist:ModelDigest"]=new string('a',64)
            }).Build();
            services.AddRacAnaAdvisory(cfg);
            // Verifier only: never resolve the lazy gateway/hosted worker.
            return services.BuildServiceProvider();
        }
        public async Task SeedAsync()
        {
            await using var db=Context();
            await db.GetService<IMigrator>().MigrateAsync(Migration);
            db.Users.AddRange(Owner,Other);
            db.UserSessions.AddRange(new RacUserSession{Id=Session,UserId=Owner.Id,ExpiresUtc=Expiry},
                new RacUserSession{Id=OtherSession,UserId=Other.Id,ExpiresUtc=Expiry});
            await db.SaveChangesAsync();
        }
        public async ValueTask DisposeAsync()
        {
            await using var db=Context();
            var b=new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            if(b.DataSource!=@"(localdb)\MSSQLLocalDB"||!b.InitialCatalog.StartsWith(DbPrefix,StringComparison.Ordinal)||
               !Guid.TryParseExact(b.InitialCatalog[DbPrefix.Length..],"N",out _))throw new InvalidOperationException("Test DB guard.");
            await db.Database.EnsureDeletedAsync();
        }
        private static RacUser User(string name)=>new(){Id=Guid.NewGuid(),UserName=name,NormalizedUserName=name.ToUpperInvariant(),
            PasswordHash="synthetic-hash-"+Guid.NewGuid().ToString("N"),Role=RacRoles.Administrator,Enabled=true};
    }

    private static ClaimsPrincipal Principal(RacUser owner,Guid session)
    {
        var fingerprint=Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(owner.PasswordHash)));
        return new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,owner.Id.ToString("D")),
            new Claim(ClaimTypes.Name,owner.UserName),new Claim(ClaimTypes.Role,owner.Role),
            new Claim("rac:session-id",session.ToString("D")),new Claim("rac:password-version",fingerprint)],RacAuthentication.Scheme));
    }

    [Fact]
    public async Task Existing_owner_and_session_join_never_crosses_user_and_fails_closed_after_mutation()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync();
        using var services=f.CreateProvider();using var scope=services.CreateScope();
        var verifier=scope.ServiceProvider.GetRequiredService<IRacAnaChecklistSessionVerifier>();var a=Principal(f.Owner,f.Session);var b=Principal(f.Other,f.OtherSession);
        Assert.True(await verifier.IsCurrentAsync(a,default));
        Assert.True(await verifier.IsCurrentAsync(b,default));
        Assert.False(await verifier.IsCurrentAsync(Principal(f.Owner,f.OtherSession),default));
        Assert.False(await verifier.IsCurrentAsync(Principal(f.Other,f.Session),default));
        Assert.False(await verifier.IsCurrentAsync(Principal(f.Owner,Guid.NewGuid()),default));

        // Additional unauthenticated claims cannot shadow the authenticated proof.
        var extra=new ClaimsIdentity([new Claim("rac:password-version",Convert.ToBase64String(new byte[32]))]);
        Assert.False(await verifier.IsCurrentAsync(new ClaimsPrincipal(new[]{extra,a.Identities.Single()}),default));
        await using(var db=f.Context())
        {
            Assert.Equal(2,await db.Users.CountAsync());Assert.Equal(2,await db.UserSessions.CountAsync());
            Assert.Equal(f.Expiry,(await db.UserSessions.SingleAsync(x=>x.Id==f.Session)).ExpiresUtc);
        }
        // Replay the original protected principal after each committed change.
        foreach(var change in new[]{"password","role","name","disabled"})
        {
            await using(var db=f.Context())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==f.Owner.Id);
                if(change=="password")user.PasswordHash="rotated-synthetic-hash";
                if(change=="role")user.Role=RacRoles.Operator;
                if(change=="name"){user.UserName="fixture-renamed";user.NormalizedUserName="FIXTURE-RENAMED";}
                if(change=="disabled")user.Enabled=false;
                await db.SaveChangesAsync();
            }
            Assert.False(await verifier.IsCurrentAsync(a,default));
            Assert.True(await verifier.IsCurrentAsync(b,default));
            await using(var db=f.Context())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==f.Owner.Id);
                user.PasswordHash=f.Owner.PasswordHash;user.Role=f.Owner.Role;user.UserName=f.Owner.UserName;
                user.NormalizedUserName=f.Owner.NormalizedUserName;user.Enabled=f.Owner.Enabled;
                await db.SaveChangesAsync();
            }
            Assert.True(await verifier.IsCurrentAsync(a,default));
        }
        await using(var db=f.Context())
            await db.UserSessions.Where(x=>x.Id==f.Session).ExecuteUpdateAsync(x=>x.SetProperty(s=>s.ExpiresUtc,DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.False(await verifier.IsCurrentAsync(a,default));Assert.True(await verifier.IsCurrentAsync(b,default));
        await using(var db=f.Context())
            await db.UserSessions.Where(x=>x.Id==f.Session).ExecuteDeleteAsync();
        Assert.False(await verifier.IsCurrentAsync(a,default));Assert.True(await verifier.IsCurrentAsync(b,default));
        await using(var db=f.Context())
        {
            Assert.Equal(2,await db.Users.CountAsync());Assert.Equal(1,await db.UserSessions.CountAsync());
            Assert.Equal(f.OtherSession,(await db.UserSessions.SingleAsync()).Id);
            Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
        }
    }
}
