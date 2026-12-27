using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RAC.Api.Security;
using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLocalChecklistQueueDiagnosticReaderTests
{
    private const string PriorMigration = "20261223143414_BrainLessonReferenceNomination";
    private const string FixturePasswordHash = "synthetic-not-a-credential";
    private static readonly DateTimeOffset Observation = new(2026,12,23,12,0,0,TimeSpan.Zero);
    private static readonly string Request = new('A',64);
    private static readonly string Receipt = new('B',64);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = Observation;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CountingFactory : IDbContextFactory<RacDbContext>
    {
        public int Calls { get; private set; }
        public RacDbContext CreateDbContext()
        {
            Calls++;
            throw new InvalidOperationException("No context may be created for this request.");
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    private sealed class ProjectionAudit : DbCommandInterceptor
    {
        public bool Capture { get; set; }
        public Action? OnQueueRead { get; set; }
        public List<string> Queries { get; } = [];
        public List<string> OtherCommands { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken=default)
        {
            if(Capture)
            {
                Queries.Add(command.CommandText);
                if(command.CommandText.Contains("[dbo].[RacLocalChecklistJob]",StringComparison.Ordinal))OnQueueRead?.Invoke();
            }
            return base.ReaderExecutingAsync(command,eventData,result,cancellationToken);
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken=default)
        {
            if(Capture)OtherCommands.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command,eventData,result,cancellationToken);
        }
        public string[] QueueQueries => Queries.Where(x=>x.Contains("[dbo].[RacLocalChecklistJob]",StringComparison.Ordinal)).ToArray();
        public void Reset(){Queries.Clear();OtherCommands.Clear();OnQueueRead=null;Capture=true;}
    }

    private sealed class Fixture : IAsyncDisposable
    {
        internal const string Prefix="RAC_LOCAL_QUEUE_DIAG_TEST_";
        private readonly string database = Prefix+Guid.NewGuid().ToString("N");
        private readonly DbContextOptions<RacDbContext> options;
        private bool reserved;
        public ProjectionAudit Audit {get;}=new();
        public Clock Time {get;}=new();
        public RacUser Owner {get;}=User("fixture-owner");
        public RacUser Other {get;}=User("fixture-other");
        public Guid Session {get;}=Guid.NewGuid();
        public Guid OtherSession {get;}=Guid.NewGuid();
        private readonly DateTimeOffset expiry;
        public DateTimeOffset Expiry=>expiry;
        public Fixture(DateTimeOffset? observation=null)
        {
            Time.Now=observation??Observation;expiry=Time.Now.AddHours(1);
            var builder=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=database,
                IntegratedSecurity=true,Encrypt=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            };
            options=new DbContextOptionsBuilder<RacDbContext>()
                .UseSqlServer(builder.ConnectionString).AddInterceptors(Audit).Options;
        }
        public RacDbContext Context()=>new(options);
        public IDbContextFactory<RacDbContext> DbFactory=>new Factory(options);
        public RacLocalChecklistQueueDiagnosticReader Reader=>new(new Factory(options),Time);
        private void RequireConnection(RacDbContext context)
        {
            var cs=new SqlConnectionStringBuilder(context.Database.GetConnectionString());
            Assert.Equal(@"(localdb)\MSSQLLocalDB",cs.DataSource);
            Assert.Equal(database,cs.InitialCatalog);
            Assert.StartsWith(Prefix,database);
            Assert.True(Guid.TryParseExact(database[Prefix.Length..],"N",out var id)&&id!=Guid.Empty);
            Assert.True(cs.IntegratedSecurity); Assert.False(cs.Pooling);
        }
        private async Task RequireIdentityAsync(RacDbContext context)
        {
            RequireConnection(context);
            Assert.Equal(database,await context.Database.SqlQueryRaw<string>("SELECT DB_NAME() AS Value").SingleAsync());
        }
        public async Task SeedAsync(bool queueSchema=true)
        {
            await using var db=Context();
            RequireConnection(db);
            Assert.False(await db.Database.CanConnectAsync());
            reserved=true;
            if(queueSchema)await db.Database.MigrateAsync();
            else await db.GetService<IMigrator>().MigrateAsync(PriorMigration);
            await RequireIdentityAsync(db);
            db.Users.AddRange(Owner,Other);
            db.UserSessions.AddRange(new RacUserSession{Id=Session,UserId=Owner.Id,ExpiresUtc=Expiry},
                new RacUserSession{Id=OtherSession,UserId=Other.Id,ExpiresUtc=Expiry});
            await db.SaveChangesAsync();
        }
        public async ValueTask DisposeAsync()
        {
            if(!reserved)return;
            Audit.Capture=false;
            await using var db=Context();
            RequireConnection(db);
            if(await db.Database.CanConnectAsync())
            {
                await RequireIdentityAsync(db);
                await db.Database.EnsureDeletedAsync();
            }
        }
        // Independent connection to the exact disposable fixture. The reader's
        // serializable session lock must prevent a concurrent session DELETE.
        public void RequireConcurrentRevocationBlocked()
        {
            using var db=Context();
            RequireConnection(db);
            using var connection=new SqlConnection(db.Database.GetConnectionString());
            connection.Open();
            using var identity=connection.CreateCommand();
            identity.CommandText="SELECT DB_NAME()";
            Assert.Equal(database,identity.ExecuteScalar());
            using var command=connection.CreateCommand();
            command.CommandTimeout=3;
            command.CommandText="SET LOCK_TIMEOUT 500; DELETE FROM [rac].[UserSessions] WHERE [Id]=@id";
            command.Parameters.AddWithValue("@id",Session);
            Assert.Equal(1222,Assert.Throws<SqlException>(()=>command.ExecuteNonQuery()).Number);
        }

        public async Task<Dictionary<string,string>> VersionsAsync()
        {
            Audit.Capture=false;
            await using var db=Context();
            var rows=await db.Set<RacLocalChecklistJobRecord>().AsNoTracking()
                .Select(x=>new{x.KeySha256,x.Version}).ToArrayAsync();
            return rows.ToDictionary(x=>x.KeySha256,x=>Convert.ToHexString(x.Version));
        }
    }

    private static RacUser User(string name)=>new()
    {
        Id=Guid.NewGuid(),UserName=name,NormalizedUserName=name.ToUpperInvariant(),
        PasswordHash=FixturePasswordHash,Role=RacRoles.Administrator,Enabled=true
    };
    private static string Fingerprint(string hash)=>Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(hash)));
    private static ClaimsPrincipal Principal(RacUser user,Guid session,string scheme="RacSession",string? version=null,
        string? ownerId=null,string role=RacRoles.Administrator)=>new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier,ownerId??user.Id.ToString("D")),
            new Claim(ClaimTypes.Name,user.UserName),
            new Claim(ClaimTypes.Role,role),
            new Claim("rac:session-id",session.ToString("D")),
            new Claim("rac:password-version",version??Fingerprint(user.PasswordHash))],scheme));

    private static RacLocalChecklistJobRecord Row(int key,RacTaskStatus status=RacTaskStatus.Pending,
        DateTimeOffset? leaseUntil=null,DateTimeOffset? updated=null)
    {
        var timestamp=updated??Observation.AddMinutes(-5);
        return new()
        {
            KeySha256=key.ToString("X64"),RequestSha256=Request,CreatedUtc=Observation.AddMinutes(-10),
            UpdatedUtc=timestamp,Status=status,Attempts=status switch {RacTaskStatus.Pending=>0,RacTaskStatus.Failed=>3,_=>1},
            LeaseId=status==RacTaskStatus.Running?Guid.NewGuid():null,LeaseUntilUtc=leaseUntil,
            CompletionLeaseId=status==RacTaskStatus.Completed?Guid.NewGuid():null,
            ReceiptSha256=status==RacTaskStatus.Completed?Receipt:null
        };
    }

    [Fact]
    public async Task Malformed_identity_revoked_permit_and_cancel_are_refused_before_context()
    {
        var factory=new CountingFactory();var clock=new Clock();var reader=new RacLocalChecklistQueueDiagnosticReader(factory,clock);
        var owner=User("fixture-owner");owner.Id=Guid.Parse("deadcafe-abcd-4abc-8abc-abcdef012345");var session=Guid.NewGuid();var valid=Principal(owner,session);
        var extra=new ClaimsPrincipal(new[]{valid.Identities.Single(),new ClaimsIdentity([new Claim(ClaimTypes.Role,RacRoles.Administrator)])});
        var duplicate=Principal(owner,session);((ClaimsIdentity)duplicate.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier,owner.Id.ToString("D")));
        foreach(var invalid in new[]{new ClaimsPrincipal(),extra,duplicate,Principal(owner,session,"Other"),
            Principal(owner,session,role:RacRoles.Operator),Principal(owner,Guid.Empty),Principal(owner,session,version:"malformed"),
            Principal(owner,session,ownerId:owner.Id.ToString("D").ToUpperInvariant()),Principal(owner,session,ownerId:Guid.Empty.ToString("D"))})
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(invalid,()=>true,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(valid,()=>false,default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.ReadAsync(valid,()=>true,new CancellationToken(true)));
        clock.Now=Observation.ToOffset(TimeSpan.FromHours(1));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(valid,()=>true,default));
        Assert.Equal(0,factory.Calls);
    }

    [Fact]
    public async Task Active_capacity_and_expiry_are_bounded_without_private_columns_or_mutation()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync();
        await using(var db=f.Context())
        {
            db.Set<RacLocalChecklistJobRecord>().AddRange(Enumerable.Range(0,98).Select(i=>Row(i)));
            db.Set<RacLocalChecklistJobRecord>().AddRange(Row(98,RacTaskStatus.Running,Observation),
                Row(99,RacTaskStatus.Running,Observation.AddMinutes(1)),Row(100,RacTaskStatus.Completed),Row(101,RacTaskStatus.Failed));
            await db.SaveChangesAsync();
        }
        var versions=await f.VersionsAsync();var principal=Principal(f.Owner,f.Session);
        f.Audit.Reset();
        var snapshot=await f.Reader.ReadAsync(principal,()=>true,default);
        Assert.Equal(new RacLocalChecklistQueueDiagnosticSnapshot(98,2,1,Observation),snapshot);
        var projection=Assert.Single(f.Audit.QueueQueries);
        Assert.Contains("TOP(",projection,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[Status]",projection,StringComparison.Ordinal);
        Assert.Contains("[UpdatedUtc]",projection,StringComparison.Ordinal);
        Assert.Contains("[LeaseUntilUtc]",projection,StringComparison.Ordinal);
        foreach(var column in new[]{"[KeySha256]","[RequestSha256]","[ReceiptSha256]","[LeaseId]","[CompletionLeaseId]","[Attempts]","[CreatedUtc]","[Version]"})
            Assert.DoesNotContain(column,projection,StringComparison.Ordinal);
        Assert.Equal(2,f.Audit.Queries.Count(x=>x.Contains("[UserSessions]",StringComparison.Ordinal)));
        Assert.All(f.Audit.Queries,sql=>Assert.StartsWith("SELECT",sql.TrimStart(),StringComparison.OrdinalIgnoreCase));
        Assert.Empty(f.Audit.OtherCommands);
        Assert.Equal(versions.OrderBy(x=>x.Key), (await f.VersionsAsync()).OrderBy(x=>x.Key));
        // Only this disposable fixture bypasses writer capacity to prove diagnostic fail-closed.
        await using(var db=f.Context())
        {
            db.Set<RacLocalChecklistJobRecord>().Add(Row(102));
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Reader.ReadAsync(principal,()=>true,default));
        await using(var db=f.Context())
        {
            db.Set<RacLocalChecklistJobRecord>().Remove(await db.Set<RacLocalChecklistJobRecord>().SingleAsync(x=>x.KeySha256==102.ToString("X64")));
            var future=await db.Set<RacLocalChecklistJobRecord>().SingleAsync(x=>x.KeySha256==0.ToString("X64"));
            future.UpdatedUtc=Observation.AddSeconds(1);
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Reader.ReadAsync(principal,()=>true,default));
    }

    [Fact]
    public async Task Session_binding_gate_revocation_expiry_and_clock_rollback_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync();var principal=Principal(f.Owner,f.Session);
        f.Audit.Reset();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Reader.ReadAsync(Principal(f.Owner,f.OtherSession),()=>true,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Reader.ReadAsync(Principal(f.Owner,f.Session,version:Fingerprint("wrong-fixture-hash")),()=>true,default));
        Assert.Empty(f.Audit.QueueQueries);

        f.Audit.Reset();var concurrentAttempt=false;
        f.Audit.OnQueueRead=()=>{f.RequireConcurrentRevocationBlocked();concurrentAttempt=true;};
        Assert.Equal(new RacLocalChecklistQueueDiagnosticSnapshot(0,0,0,Observation),
            await f.Reader.ReadAsync(principal,()=>true,default));
        Assert.True(concurrentAttempt);
        Assert.Single(f.Audit.QueueQueries);

        f.Audit.Reset();var permit=true;f.Audit.OnQueueRead=()=>permit=false;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Reader.ReadAsync(principal,()=>permit,default));
        Assert.Single(f.Audit.QueueQueries);Assert.Empty(f.Audit.OtherCommands);
        f.Audit.Reset();f.Audit.OnQueueRead=()=>f.Time.Now=Observation.AddTicks(-1);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Reader.ReadAsync(principal,()=>true,default));
        f.Time.Now=Observation;f.Audit.Reset();f.Audit.OnQueueRead=()=>f.Time.Now=f.Expiry;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Reader.ReadAsync(principal,()=>true,default));
        f.Time.Now=Observation;f.Audit.Capture=false;f.Audit.OnQueueRead=null;

        foreach(var change in new[]{"password","role","name","disabled","expiry","revoked"})
        {
            await using(var db=f.Context())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==f.Owner.Id);
                var session=await db.UserSessions.SingleAsync(x=>x.Id==f.Session);
                if(change=="password")user.PasswordHash="changed-synthetic-hash";
                if(change=="role")user.Role=RacRoles.Operator;
                if(change=="name"){user.UserName="fixture-renamed";user.NormalizedUserName="FIXTURE-RENAMED";}
                if(change=="disabled")user.Enabled=false;
                if(change=="expiry")session.ExpiresUtc=Observation;
                if(change=="revoked")db.UserSessions.Remove(session);
                await db.SaveChangesAsync();
            }
            f.Audit.Reset();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Reader.ReadAsync(principal,()=>true,default));
            Assert.Empty(f.Audit.QueueQueries);
            f.Audit.Capture=false;
            await using(var db=f.Context())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==f.Owner.Id);
                user.PasswordHash=FixturePasswordHash;user.Role=RacRoles.Administrator;user.UserName=f.Owner.UserName;
                user.NormalizedUserName=f.Owner.NormalizedUserName;user.Enabled=true;
                var session=await db.UserSessions.SingleOrDefaultAsync(x=>x.Id==f.Session);
                if(session is null)db.UserSessions.Add(new RacUserSession{Id=f.Session,UserId=f.Owner.Id,ExpiresUtc=f.Expiry});
                else session.ExpiresUtc=f.Expiry;
                await db.SaveChangesAsync();
            }
        }
        Assert.Equal(new RacLocalChecklistQueueDiagnosticSnapshot(0,0,0,Observation),await f.Reader.ReadAsync(principal,()=>true,default));
    }

    [Fact]
    public async Task Missing_queue_schema_is_unavailable_not_an_empty_snapshot()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync(queueSchema:false);
        await Assert.ThrowsAsync<SqlException>(()=>f.Reader.ReadAsync(Principal(f.Owner,f.Session),()=>true,default));
    }

    private const string DiagnosticFlag="Specialists:AnaAdvisory:LocalChecklist:QueueDiagnostic:Enabled";
    private const string SqlFlag="Specialists:AnaAdvisory:LocalChecklist:QueueDiagnostic:SqlReaderEnabled";
    private const string DiagnosticPath="/api/admin/local-checklist-queue/status";

    [Theory]
    [InlineData(null,null,false)]
    [InlineData("true",null,false)]
    [InlineData("false","true",false)]
    [InlineData("true","false",false)]
    [InlineData("true","TRUE",false)]
    [InlineData("TRUE","true",false)]
    [InlineData("true","true",true)]
    public void SqlReaderRegistrationIsExplicitAndDoesNotResolveDatabase(string? endpoint,string? sql,bool expected)
    {
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {[DiagnosticFlag]=endpoint,[SqlFlag]=sql}).Build();
        var services=new ServiceCollection();
        var factory=new CountingFactory();
        services.AddSingleton<IDbContextFactory<RacDbContext>>(factory);
        services.AddRacLocalChecklistQueueDiagnostic(configuration);
        Assert.Equal(expected,services.Any(x=>x.ServiceType==typeof(IRacLocalChecklistQueueDiagnostic)));
        using var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateOnBuild=true,ValidateScopes=true});
        using var scope=provider.CreateScope();
        if(expected)Assert.IsType<RacLocalChecklistQueueDiagnosticReader>(scope.ServiceProvider.GetRequiredService<IRacLocalChecklistQueueDiagnostic>());
        else Assert.Null(scope.ServiceProvider.GetService<IRacLocalChecklistQueueDiagnostic>());
        Assert.Equal(0,factory.Calls);
        configuration[SqlFlag]="true";configuration[DiagnosticFlag]="true";
        if(!expected)Assert.Null(scope.ServiceProvider.GetService<IRacLocalChecklistQueueDiagnostic>());
    }

    [Fact]
    public async Task ComposedSqlReaderEndpointUsesRealCookieSessionAndNeverWrites()
    {
        if(!OperatingSystem.IsWindows())return;
        var now=DateTimeOffset.UtcNow;
        await using var f=new Fixture(now);await f.SeedAsync();
        await using(var db=f.Context())
        {
            db.Set<RacLocalChecklistJobRecord>().AddRange(Row(1),Row(2,RacTaskStatus.Running,now.AddMinutes(-1)),
                Row(3,RacTaskStatus.Running,now.AddMinutes(5)),Row(4,RacTaskStatus.Completed));
            await db.SaveChangesAsync();
        }
        var versions=await f.VersionsAsync();
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration[DiagnosticFlag]="true";
        builder.Configuration[SqlFlag]="true";
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddSingleton<IDbContextFactory<RacDbContext>>(f.DbFactory);
        builder.Services.AddRacAuthentication(true);
        builder.Services.AddRacLocalChecklistQueueDiagnostic(builder.Configuration);
        await using var app=builder.Build();
        app.UseRacSecurity();app.MapRacLocalChecklistQueueDiagnostic();
        await app.StartAsync();
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){BaseAddress=new Uri(app.Urls.Single())};
        var ticket=new AuthenticationTicket(Principal(f.Owner,f.Session),
            new AuthenticationProperties{ExpiresUtc=now.AddMinutes(5)},RacAuthentication.Scheme);
        var cookie="RAC.Session="+app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(RacAuthentication.Scheme).TicketDataFormat.Protect(ticket);
        async Task<JsonElement> Call(HttpStatusCode expected,bool includeCookie=true,bool csrf=true)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,DiagnosticPath);
            if(includeCookie)request.Headers.Add("Cookie",cookie);
            if(csrf)request.Headers.Add(RacAuthentication.CsrfHeader,"1");
            using var response=await client.SendAsync(request);
            Assert.Equal(expected,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
            var body=await response.Content.ReadAsStringAsync();
            if(expected!=HttpStatusCode.OK){Assert.True(string.IsNullOrWhiteSpace(body));return default;}
            using var doc=JsonDocument.Parse(body);
            Assert.DoesNotContain(f.Owner.UserName,body,StringComparison.Ordinal);
            Assert.DoesNotContain(f.Session.ToString("D"),body,StringComparison.Ordinal);
            Assert.DoesNotContain(Request,body,StringComparison.Ordinal);
            return doc.RootElement.Clone();
        }
        try
        {
            f.Audit.Reset();
            await Call(HttpStatusCode.Unauthorized,includeCookie:false);
            await Call(HttpStatusCode.Forbidden,csrf:false);
            Assert.Empty(f.Audit.QueueQueries);
            f.Audit.Reset();
            var result=await Call(HttpStatusCode.OK);
            Assert.Equal(1,result.GetProperty("pending").GetInt32());
            Assert.Equal(2,result.GetProperty("running").GetInt32());
            Assert.Equal(1,result.GetProperty("expiredRunning").GetInt32());
            Assert.Equal(97,result.GetProperty("remaining").GetInt32());
            Assert.Equal("GLOBAL_ACTIVE_METADATA",result.GetProperty("scope").GetString());
            foreach(var name in new[]{"dispatchAuthorized","executionAuthorized","tradingAuthorized"})Assert.False(result.GetProperty(name).GetBoolean());
            Assert.Equal(10,result.EnumerateObject().Count());
            Assert.Single(f.Audit.QueueQueries);
            Assert.True(f.Audit.Queries.Count(q=>q.Contains("[UserSessions]",StringComparison.Ordinal))>=3);
            Assert.Empty(f.Audit.OtherCommands);
            Assert.Equal(versions.OrderBy(x=>x.Key),(await f.VersionsAsync()).OrderBy(x=>x.Key));
            f.Audit.Reset();
            f.Audit.OnQueueRead=()=>builder.Configuration[SqlFlag]="false";
            await Call(HttpStatusCode.ServiceUnavailable);
            Assert.Single(f.Audit.QueueQueries);
            Assert.Empty(f.Audit.OtherCommands);
            builder.Configuration[SqlFlag]="true";
            f.Audit.Reset();
            await Call(HttpStatusCode.ServiceUnavailable);
            Assert.Empty(f.Audit.QueueQueries);
            f.Audit.Capture=false;
            await using(var db=f.Context())
            {
                db.UserSessions.Remove(await db.UserSessions.SingleAsync(x=>x.Id==f.Session));
                await db.SaveChangesAsync();
            }
            f.Audit.Reset();
            await Call(HttpStatusCode.Unauthorized);
            Assert.Empty(f.Audit.QueueQueries);
            Assert.Empty(f.Audit.OtherCommands);
            Assert.Equal(versions.OrderBy(x=>x.Key),(await f.VersionsAsync()).OrderBy(x=>x.Key));
        }
        finally{await app.StopAsync();}
    }
}
