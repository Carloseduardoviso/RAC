using System.Security.Claims;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacBrainDepartmentGraphReaderTests
{
    private const string Registry="20261222182415_OrganizationDepartmentRegistry";
    private const string BeforeRegistry="20261222181839_OrganizationLeadershipDemandEvidence";
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private sealed class Fixture:IDisposable
    {
        public Factory ContextFactory{get;}
        public Guid OwnerId{get;}=Guid.NewGuid();
        public Guid SessionId{get;}=Guid.NewGuid();
        public Fixture(bool registry=true)
        {
            var connection=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_BRAIN_GRAPH_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            ContextFactory=new(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options);
            try
            {
                using var db=ContextFactory.CreateDbContext();
                db.GetService<IMigrator>().Migrate(registry?Registry:BeforeRegistry);
                db.Users.Add(new RacUser{Id=OwnerId,UserName="synthetic-owner",NormalizedUserName="SYNTHETIC-OWNER",
                    PasswordHash="synthetic-not-a-credential",Role=RacRoles.Administrator,Enabled=true});
                db.UserSessions.Add(new RacUserSession{Id=SessionId,UserId=OwnerId,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(15)});
                db.SaveChanges();
            }
            catch{Dispose();throw;}
        }
        public ClaimsPrincipal Principal(string role=RacRoles.Administrator,Guid? user=null,Guid? session=null,string scheme="RacSession")=>
            new(new ClaimsIdentity(new[]{
                new Claim(ClaimTypes.NameIdentifier,(user??OwnerId).ToString()),
                new Claim(ClaimTypes.Role,role),
                new Claim("rac:session-id",(session??SessionId).ToString())},scheme));
        public RacBrainDepartmentGraphReader Reader()=>new(ContextFactory);
        public async Task SeedAsync(bool secondMember=false)
        {
            var store=new RacOrganizationDepartmentStore(ContextFactory);
            await store.CreateAsync("research-a","synthetic-name-never-projected",["MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"],default);
            await store.CreateAsync("research-b","synthetic-other-department",["QUANTITATIVE_RESEARCH"],default);
            await store.AssignAsync("daniel","research-a",null,default);
            await store.AssignAsync("gabriel",secondMember?"research-a":"research-b",null,default);
        }
        public void Dispose()
        {
            using var db=ContextFactory.CreateDbContext();db.Database.EnsureDeleted();
        }
    }

    [Fact]
    public async Task Registered_membership_becomes_scoped_graph_without_private_fields_or_authority()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();await db.SeedAsync();
        var graph=await db.Reader().ReadAsync(db.Principal(),"research-a",20,default);
        Assert.Equal("DEPARTMENT",graph.Scope.Kind);
        Assert.Equal("research-a",graph.Scope.Id);
        Assert.Equal("SCOPED_METADATA_ONLY",graph.Status);
        Assert.Equal(new[]{"agent-daniel","department-research-a"},graph.Nodes.Select(n=>n.Id));
        var relation=Assert.Single(graph.Relations);
        Assert.Equal("agent-daniel",relation.FromId);
        Assert.Equal("department-research-a",relation.ToId);
        Assert.Equal("MEMBER_OF",relation.Type);
        Assert.Equal("DECLARED_FACT",relation.Basis);
        Assert.Equal("REGISTRY",relation.Provenance.OriginType);
        Assert.Equal(64,relation.Provenance.OriginSha256.Length);
        Assert.True(relation.Provenance.ExpiresUtc>relation.Provenance.ObservedUtc);
        Assert.False(graph.AuthorizationVerified);Assert.False(graph.OriginContentVerified);
        Assert.False(graph.ExecutionAuthorized);Assert.False(graph.TradingAuthorized);
        var json=JsonSerializer.Serialize(graph);
        Assert.DoesNotContain("gabriel",json);
        Assert.DoesNotContain("research-b",json);
        Assert.DoesNotContain("synthetic-name-never-projected",json);
        Assert.DoesNotContain("synthetic-not-a-credential",json);
        Assert.DoesNotContain("MARKET_DISCOVERY",json);
        Assert.DoesNotContain(db.SessionId.ToString(),json);
        Assert.DoesNotContain(db.OwnerId.ToString(),json);
    }

    [Fact]
    public async Task Missing_or_wrong_scheme_role_or_session_claim_is_denied()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();await db.SeedAsync();var reader=db.Reader();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(new ClaimsPrincipal(),"research-a",20,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(db.Principal(role:RacRoles.Operator),"research-a",20,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(db.Principal(scheme:"Other"),"research-a",20,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(db.Principal(session:Guid.NewGuid()),"research-a",20,default));
        var ambiguous=db.Principal();ambiguous.AddIdentity(new ClaimsIdentity());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(ambiguous,"research-a",20,default));
    }

    [Fact]
    public async Task Disabled_or_downgraded_owner_and_expired_or_revoked_session_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        using var fixture=new Fixture();await fixture.SeedAsync();
        var reader=fixture.Reader();var principal=fixture.Principal();
        using(var db=fixture.ContextFactory.CreateDbContext())
        {
            var owner=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);
            owner.Enabled=false;await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(principal,"research-a",20,default));
            owner.Enabled=true;owner.Role=RacRoles.Operator;await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(principal,"research-a",20,default));
            owner.Role=RacRoles.Administrator;await db.SaveChangesAsync();
            var session=await db.UserSessions.SingleAsync(x=>x.Id==fixture.SessionId);
            session.ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(-5);await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(principal,"research-a",20,default));
            db.UserSessions.Remove(session);await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(principal,"research-a",20,default));
        }
    }
    [Fact]
    public async Task Unknown_inactive_and_case_alias_departments_do_not_return_graph()
    {
        if(!OperatingSystem.IsWindows())return;
        using var fixture=new Fixture();await fixture.SeedAsync();
        var store=new RacOrganizationDepartmentStore(fixture.ContextFactory);
        await store.CreateAsync("inactive","synthetic inactive",["MARKET_DISCOVERY"],default);
        await store.DeactivateAsync("inactive",default);
        var reader=fixture.Reader();var principal=fixture.Principal();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(principal,"unknown",20,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(principal,"inactive",20,default));
        using(var db=fixture.ContextFactory.CreateDbContext())
        {
            db.OrganizationDepartments.Add(new RacOrganizationDepartment{Id="Alias-Case",Name="synthetic",Active=true,RolesJson="[]"});
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(principal,"alias-case",20,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadAsync(principal,"Research-A",20,default));
    }

    [Fact]
    public async Task Bounded_graph_refuses_overflow_instead_of_returning_partial_roster()
    {
        if(!OperatingSystem.IsWindows())return;
        using var fixture=new Fixture();await fixture.SeedAsync(secondMember:true);
        var reader=fixture.Reader();var principal=fixture.Principal();
        await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadAsync(principal,"research-a",0,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadAsync(principal,"research-a",501,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(principal,"research-a",1,default));
        var graph=await reader.ReadAsync(principal,"research-a",2,default);
        Assert.Equal(3,graph.Nodes.Count);Assert.Equal(2,graph.Relations.Count);
    }

    [Fact]
    public async Task Registry_provenance_hash_changes_only_when_selected_membership_changes()
    {
        if(!OperatingSystem.IsWindows())return;
        using var fixture=new Fixture();await fixture.SeedAsync();
        var reader=fixture.Reader();var principal=fixture.Principal();
        string OriginHash(RAC.Application.RacBrainSnapshot graph)=>graph.Nodes.First().Provenance.Single().OriginSha256;
        var first=await reader.ReadAsync(principal,"research-a",20,default);
        var store=new RacOrganizationDepartmentStore(fixture.ContextFactory);
        await store.CreateAsync("research-c","synthetic new unrelated",["QUANTITATIVE_RESEARCH"],default);
        await store.AssignAsync("gabriel","research-c","research-b",default);
        var unrelated=await reader.ReadAsync(principal,"research-a",20,default);
        Assert.Equal(OriginHash(first),OriginHash(unrelated));
        await store.CreateAsync("research-d","synthetic new",["MARKET_DISCOVERY"],default);
        await store.AssignAsync("daniel","research-d","research-a",default);
        var changed=await reader.ReadAsync(principal,"research-a",20,default);
        Assert.NotEqual(OriginHash(first),OriginHash(changed));
        Assert.Single(changed.Nodes);Assert.Empty(changed.Relations);
    }

    [Fact]
    public async Task Older_schema_is_not_interpreted_as_empty_department_graph()
    {
        if(!OperatingSystem.IsWindows())return;
        using var fixture=new Fixture(registry:false);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>fixture.Reader().ReadAsync(
            fixture.Principal(),"research-a",20,default));
    }

    [Fact]
    public async Task Sql_failure_after_migration_never_returns_fallback_graph()
    {
        if(!OperatingSystem.IsWindows())return;
        using var fixture=new Fixture();await fixture.SeedAsync();
        using(var db=fixture.ContextFactory.CreateDbContext())
            await db.Database.ExecuteSqlRawAsync("DROP TABLE rac.OrganizationDepartmentAssignments");
        await Assert.ThrowsAsync<SqlException>(()=>fixture.Reader().ReadAsync(fixture.Principal(),"research-a",20,default));
    }
}