using System.Data;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacBrainRegistryRoleIntegrityTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private sealed class Fixture:IAsyncDisposable
    {
        internal Factory ContextFactory{get;}
        internal Guid Owner{get;}=Guid.NewGuid();
        internal Guid Session{get;}=Guid.NewGuid();
        private Fixture(Factory factory)=>ContextFactory=factory;
        internal ClaimsPrincipal Principal=>new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier,Owner.ToString("D")),
            new Claim(ClaimTypes.Role,RacRoles.Administrator),
            new Claim("rac:session-id",Session.ToString("D"))],"RacSession"));

        internal static async Task<Fixture> CreateAsync()
        {
            Assert.True(OperatingSystem.IsWindows());
            var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",
                InitialCatalog="RAC_BRAIN_ROLE_INTEGRITY_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15}.ConnectionString;
            var f=new Fixture(new Factory(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options));
            try
            {
                await using(var db=f.ContextFactory.CreateDbContext())
                {
                    await db.Database.MigrateAsync();
                    db.Users.Add(new RacUser{Id=f.Owner,UserName="synthetic-owner",NormalizedUserName="SYNTHETIC-OWNER",
                        PasswordHash="synthetic-not-login",Role=RacRoles.Administrator});
                    db.UserSessions.Add(new RacUserSession{Id=f.Session,UserId=f.Owner,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(10)});
                    await db.SaveChangesAsync();
                }
                var store=new RacOrganizationDepartmentStore(f.ContextFactory);
                await store.CreateAsync("research-a","synthetic selected label",["MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"],default);
                await store.CreateAsync("research-b","synthetic unrelated label",["QUANTITATIVE_RESEARCH"],default);
                await store.AssignAsync("daniel","research-a",null,default);
                await store.AssignAsync("gabriel","research-b",null,default);
                return f;
            }
            catch{await f.DisposeAsync();throw;}
        }

        internal async Task SetRole(string role)
        {
            await using var db=ContextFactory.CreateDbContext();
            (await db.OrganizationMembers.SingleAsync(x=>x.Id=="daniel")).Role=role;
            await db.SaveChangesAsync();
        }
        internal async Task SetRoles(string department,string json)
        {
            await using var db=ContextFactory.CreateDbContext();
            (await db.OrganizationDepartments.SingleAsync(x=>x.Id==department)).RolesJson=json;
            await db.SaveChangesAsync();
        }
        internal async Task AssertNoAuthorityAsync()
        {
            await using var db=ContextFactory.CreateDbContext();
            Assert.False(await db.AgentCredentials.AnyAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        public async ValueTask DisposeAsync()
        {
            await using var cleanup=ContextFactory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData("AUDIT")]
    [InlineData("market_discovery")]
    public async Task RoleDriftCannotPublishMemberOfOrCompareOrCaptureReceipt(string invalidRole)
    {
        await using var f=await Fixture.CreateAsync();
        var original=await RacBrainOwnerGraphAccess.CaptureReceiptAsync(f.ContextFactory,f.Principal,"research-a",20,default);
        Assert.True(original.ReceiptChanged);
        await f.SetRole(invalidRole);

        // Collect all three outcomes before asserting; even the uncorrected
        // implementation demonstrates graph/compare/capture behavior together.
        Exception?[] outcomes=[
            await Record.ExceptionAsync(()=>RacBrainOwnerGraphAccess.ReadDepartmentAsync(f.ContextFactory,f.Principal,"research-a",20,default)),
            await Record.ExceptionAsync(()=>RacBrainOwnerGraphAccess.CompareReceiptAsync(f.ContextFactory,f.Principal,"research-a",20,default)),
            await Record.ExceptionAsync(()=>RacBrainOwnerGraphAccess.CaptureReceiptAsync(f.ContextFactory,f.Principal,"research-a",20,default))];
        Assert.All(outcomes,x=>Assert.IsType<InvalidOperationException>(x));
        await using(var db=f.ContextFactory.CreateDbContext())
        {
            var persisted=await db.BrainDepartmentGraphReceipts.AsNoTracking().SingleAsync();
            Assert.Equal(original.Current.OriginSha256,persisted.OriginSha256);
            Assert.Equal(original.Current.ObservedUtc,persisted.ObservedUtc);
            Assert.Equal(original.Current.MemberCount,persisted.MemberCount);
        }
        await f.AssertNoAuthorityAsync();
    }

    [Theory]
    [InlineData("invalid-json")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("noncanonical")]
    [InlineData("oversized")]
    public async Task MalformedOrUnboundedSelectedRoleMetadataCannotBeCertified(string scenario)
    {
        await using var f=await Fixture.CreateAsync();
        string json=scenario switch {
            "invalid-json"=>"{broken]",
            "empty"=>"[]",
            "duplicate"=>"[\"MARKET_DISCOVERY\",\"MARKET_DISCOVERY\"]",
            "noncanonical"=>"[ \"MARKET_DISCOVERY\" ]",
            "oversized"=>new string('x',32769),
            _=>throw new ArgumentException("Unknown fixture case.")
        };
        await f.SetRoles("research-a",json);
        Exception?[] outcomes=[
            await Record.ExceptionAsync(()=>RacBrainOwnerGraphAccess.ReadDepartmentAsync(f.ContextFactory,f.Principal,"research-a",20,default)),
            await Record.ExceptionAsync(()=>RacBrainOwnerGraphAccess.CaptureReceiptAsync(f.ContextFactory,f.Principal,"research-a",20,default))];
        Assert.All(outcomes,x=>Assert.IsType<InvalidOperationException>(x));
        await using(var db=f.ContextFactory.CreateDbContext())
            Assert.False(await db.BrainDepartmentGraphReceipts.AnyAsync());
        await f.AssertNoAuthorityAsync();
    }

    [Fact]
    public async Task SharedReaderRequiresSerializableTransactionForCanonicalEvidence()
    {
        await using var f=await Fixture.CreateAsync();
        await using var db=f.ContextFactory.CreateDbContext();
        var owner=(f.Owner,f.Session);
        var noTransaction=await Record.ExceptionAsync(()=>RacBrainDepartmentGraphReader.ReadRegistryWithinTransactionAsync(db,owner,"research-a",20,default));
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var wrongTransaction=await Record.ExceptionAsync(()=>RacBrainDepartmentGraphReader.ReadRegistryWithinTransactionAsync(db,owner,"research-a",20,default));
        Assert.IsType<InvalidOperationException>(noTransaction);
        Assert.IsType<InvalidOperationException>(wrongTransaction);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task ValidRoleSetEvolutionAndCorruptUnrelatedScopeDoNotChangeMembershipOnlyOrigin()
    {
        await using var f=await Fixture.CreateAsync();
        var initial=await RacBrainOwnerGraphAccess.ReadDepartmentAsync(f.ContextFactory,f.Principal,"research-a",20,default);
        var captured=await RacBrainOwnerGraphAccess.CaptureReceiptAsync(f.ContextFactory,f.Principal,"research-a",20,default);
        await f.SetRoles("research-b","not-json-unrelated");
        await f.SetRoles("research-a","[\"AUDIT\",\"MARKET_DISCOVERY\",\"QUANTITATIVE_RESEARCH\"]");
        var after=await RacBrainOwnerGraphAccess.ReadDepartmentAsync(f.ContextFactory,f.Principal,"research-a",20,default);
        var compared=await RacBrainOwnerGraphAccess.CompareReceiptAsync(f.ContextFactory,f.Principal,"research-a",20,default);
        Assert.Equal("SCOPED_METADATA_ONLY",after.Status);
        Assert.Equal(initial.Nodes.First().Provenance.Single().OriginSha256,after.Nodes.First().Provenance.Single().OriginSha256);
        Assert.Equal(captured.Current.OriginSha256,compared.Current.OriginSha256);
        Assert.Equal("MATCH",compared.Status);
        Assert.False(compared.ReceiptChanged);
        Assert.Single(after.Relations);
        Assert.Equal("MEMBER_OF",after.Relations.Single().Type);
        Assert.False(after.AuthorizationVerified);
        Assert.False(after.OriginContentVerified);
        Assert.False(after.TradingAuthorized);
        Assert.False(after.ExecutionAuthorized);
        var payload=JsonSerializer.Serialize(after);
        Assert.DoesNotContain("synthetic selected label",payload);
        Assert.DoesNotContain("synthetic unrelated label",payload);
        Assert.DoesNotContain("MARKET_DISCOVERY",payload);
        Assert.DoesNotContain("not-json-unrelated",payload);
        await f.AssertNoAuthorityAsync();
    }
}
