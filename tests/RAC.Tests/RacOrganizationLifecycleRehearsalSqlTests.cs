using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

// Contract-first RED: discovery asserts the internal rehearsal entry point
// exists. Once it does, these same tests exercise the actual fixture store.
public sealed class RacOrganizationLifecycleRehearsalSqlTests
{
    private const string Member="fixture-life-member";
    private const string Essential="fixture-life-essential";
    private static Type StoreType()=>Assert.IsAssignableFrom<Type>(typeof(RacDbContext).Assembly.GetType(
        "RAC.Infrastructure.RacOrganizationLifecycleRehearsalStore"));
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class FailAfterSave:SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,int result,CancellationToken ct=default)
            =>throw new InvalidOperationException("Synthetic failure before commit.");
    }

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        internal Guid Owner=Guid.NewGuid(),Risk=Guid.NewGuid(),OwnerSession=Guid.NewGuid(),RiskSession=Guid.NewGuid();
        private Fixture(DbContextOptions<RacDbContext> options)=>this.options=options;
        internal RacDbContext Context()=>new(options);
        internal Factory Factory(bool fail=false)=>new(fail?new DbContextOptionsBuilder<RacDbContext>(options)
            .AddInterceptors(new FailAfterSave()).Options:options);
        internal static async Task<Fixture> Create()
        {
            Assert.True(OperatingSystem.IsWindows());
            var cs=new SqlConnectionStringBuilder {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_LIFECYCLE_REHEARSAL_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var f=new Fixture(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options);
            try
            {
                await using var db=f.Context();
                await db.Database.MigrateAsync();
                var now=DateTimeOffset.UtcNow;
                db.OrganizationMembers.AddRange(
                    new RacOrganizationMember{Id=Member,Name="Synthetic member",Role="AUDIT",ReportsTo="carlos",State="REGISTERED",CreatedUtc=now},
                    new RacOrganizationMember{Id=Essential,Name="Synthetic essential",Role="AUDIT",ReportsTo="carlos",State="REGISTERED",Essential=true,CreatedUtc=now});
                db.OrganizationLifecycle.AddRange(
                    new RacOrganizationLifecycle{MemberId=Member,State="REGISTERED",Reason="FIXTURE_LIFECYCLE_BASELINE",RecordedUtc=now},
                    new RacOrganizationLifecycle{MemberId=Essential,State="REGISTERED",Reason="FIXTURE_LIFECYCLE_BASELINE",RecordedUtc=now});
                db.Users.AddRange(
                    new RacUser{Id=f.Owner,UserName="fixture-owner",NormalizedUserName="FIXTURE-OWNER",PasswordHash="NOT_A_LOGIN",Role=RacRoles.Administrator},
                    new RacUser{Id=f.Risk,UserName="fixture-risk",NormalizedUserName="FIXTURE-RISK",PasswordHash="NOT_A_LOGIN",Role=RacRoles.RiskReviewer});
                db.UserSessions.AddRange(new RacUserSession{Id=f.OwnerSession,UserId=f.Owner,ExpiresUtc=now.AddMinutes(10)},
                    new RacUserSession{Id=f.RiskSession,UserId=f.Risk,ExpiresUtc=now.AddMinutes(10)});
                await db.SaveChangesAsync();
                return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        internal (RacOrganizationTransferRehearsalStore.Consent Owner,RacOrganizationTransferRehearsalStore.Consent Risk)
            Approvals(Guid operation,string digest)
        {
            var until=DateTimeOffset.UtcNow.AddMinutes(1);
            return (new(Owner,OwnerSession,operation,digest,until,true),new(Risk,RiskSession,operation,digest,until,true));
        }
        public async ValueTask DisposeAsync()
        {
            await using var db=Context();
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static object Store(Factory f)=>Activator.CreateInstance(StoreType(),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,
        binder:null,args:[f],culture:null)!;
    private static T Property<T>(object value,string name)=>Assert.IsType<T>(value.GetType().GetProperty(name)!.GetValue(value));
    private static async Task<object> Invoke(object store,string method,params object?[] parameters)
    {
        var entry=store.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        Assert.NotNull(entry);
        try
        {
            var task=Assert.IsAssignableFrom<Task>(entry.Invoke(store,parameters));
            await task;
            return task.GetType().GetProperty("Result")!.GetValue(task)!;
        }
        catch(TargetInvocationException ex) when(ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
    private static Task<object> Inspect(object store,string member,string target,RacOrganizationTrainingPolicy.Observation[]? observations=null,string? continuity=null)
        =>Invoke(store,"InspectAsync",member,target,observations,continuity,CancellationToken.None);

    private static Task<object> Apply(object store,string member,string target,Guid operation,string digest,
        RacOrganizationTransferRehearsalStore.Consent owner,RacOrganizationTransferRehearsalStore.Consent risk,
        RacOrganizationTrainingPolicy.Observation[]? observations=null,string? continuity=null)
        =>Invoke(store,"ApplyAsync",operation,member,target,digest,owner,risk,observations,continuity,CancellationToken.None);
    private static async Task<object> Transition(Fixture f,object store,string target,
        RacOrganizationTrainingPolicy.Observation[]? observations=null,string? continuity=null)
    {
        var preview=await Inspect(store,Member,target,observations,continuity);
        Assert.True(Property<bool>(preview,"Eligible"));
        Assert.False(Property<bool>(preview,"OperationallyAuthorized"));
        var digest=Property<string>(preview,"EvidenceSha256");
        var operation=Guid.NewGuid();var consent=f.Approvals(operation,digest);
        var receipt=await Apply(store,Member,target,operation,digest,consent.Owner,consent.Risk,observations,continuity);
        Assert.True(Property<bool>(receipt,"Applied"));
        Assert.False(Property<bool>(receipt,"OperationallyAuthorized"));
        Assert.False(Property<bool>(receipt,"TradingAuthorized"));
        var replay=await Apply(store,Member,target,operation,digest,consent.Owner,consent.Risk,observations,continuity);
        Assert.False(Property<bool>(replay,"Applied"));
        Assert.True(Property<bool>(replay,"Replayed"));
        return receipt;
    }
    private static async Task AssertState(Fixture f,string state,int auditCount)
    {
        await using var db=f.Context();
        var member=await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==Member);
        Assert.Equal(state,member.State);
        Assert.Equal("AUDIT",member.Role);
        Assert.Equal("carlos",member.ReportsTo);
        Assert.False(member.Essential);
        Assert.Equal(auditCount,await db.OrganizationLifecycle.CountAsync(x=>x.MemberId==Member));
        Assert.False(await db.AgentCredentials.AnyAsync());
        Assert.False(await db.OrganizationComputeReservations.AnyAsync());
        Assert.False(await db.Orders.AnyAsync());
        Assert.False(await db.TestnetOrders.AnyAsync());
    }

    [Fact]
    public async Task PendingOrUnknownTasksPreventDeactivationAndReversalRetainsHistory()
    {
        _=StoreType();
        await using var f=await Fixture.Create();
        var store=Store(f.Factory());
        var id=Guid.NewGuid();
        await using(var db=f.Context())
        {
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=id,Leader="carlos",Specialist=Member,Description="SYNTHETIC_TASK_ONLY",
                Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        await Transition(f,store,"DRAINING");
        await AssertState(f,"DRAINING",2);
        Assert.False(Property<bool>(await Inspect(store,Member,"DEACTIVATED"),"Eligible"));
        await using(var db=f.Context())
        {
            (await db.AgentTasks.SingleAsync(x=>x.Id==id)).Status="CORRUPT";
            await db.SaveChangesAsync();
        }
        Assert.False(Property<bool>(await Inspect(store,Member,"DEACTIVATED"),"Eligible"));
        await Transition(f,store,"REGISTERED");
        await AssertState(f,"REGISTERED",3);
        await using var check=f.Context();
        Assert.Equal("CORRUPT",(await check.AgentTasks.SingleAsync(x=>x.Id==id)).Status);
    }

    [Fact]
    public async Task ReactivationRequiresFullSyntheticCompetencyAndContinuityOfHistory()
    {
        _=StoreType();
        await using var f=await Fixture.Create();
        var store=Store(f.Factory());
        Assert.False(Property<bool>(await Inspect(store,Essential,"DRAINING"),"Eligible"));
        await Transition(f,store,"DRAINING");
        await Transition(f,store,"DEACTIVATED");
        await AssertState(f,"DEACTIVATED",3);
        var missing=await Inspect(store,Member,"REGISTERED");
        Assert.False(Property<bool>(missing,"Eligible"));
        string continuity=Property<string>(missing,"HistoryContinuitySha256");
        var plan=RacOrganizationTrainingPolicy.Create(Member,"AUDIT");
        var observations=plan.RequiredModules.Select(m=>new RacOrganizationTrainingPolicy.Observation(m,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("SYNTHETIC_LIFECYCLE_ONLY:"+m))),true,DateTimeOffset.UtcNow,plan.PlanId)).ToArray();
        Assert.False(Property<bool>(await Inspect(store,Member,"REGISTERED",observations[..^1],continuity),"Eligible"));
        Assert.False(Property<bool>(await Inspect(store,Member,"REGISTERED",observations,new string('A',64)),"Eligible"));
        await Transition(f,store,"REGISTERED",observations,continuity);
        await AssertState(f,"REGISTERED",4);
    }

    [Fact]
    public async Task ConsentMustBeDistinctCurrentAndExactAndFailedTransactionLeavesNoAudit()
    {
        _=StoreType();
        await using var f=await Fixture.Create();
        var store=Store(f.Factory());
        var preview=await Inspect(store,Member,"DRAINING");
        var digest=Property<string>(preview,"EvidenceSha256");
        var operation=Guid.NewGuid();var consent=f.Approvals(operation,digest);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Apply(store,Member,"DRAINING",operation,digest,consent.Owner,consent.Owner));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Apply(store,Member,"DRAINING",operation,digest,consent.Owner,consent.Risk with {Approved=false}));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Apply(store,Member,"DRAINING",operation,digest,consent.Owner,consent.Risk with {ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(-1)}));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Apply(Store(f.Factory(fail:true)),Member,"DRAINING",operation,digest,consent.Owner,consent.Risk));
        await AssertState(f,"REGISTERED",1);
        await using(var db=f.Context())
        {
            var row=await db.OrganizationMembers.SingleAsync(x=>x.Id==Member);
            row.Name="Synthetic changed snapshot";
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Apply(store,Member,"DRAINING",operation,digest,consent.Owner,consent.Risk));
        await AssertState(f,"REGISTERED",1);
    }

    [Fact]
    public async Task NonFixtureDatabaseDeniedBeforeConnection()
    {
        _=StoreType();
        var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_LIFECYCLE_REHEARSAL_invalid",
            IntegratedSecurity=true,Pooling=false,TrustServerCertificate=true,ConnectTimeout=1}.ConnectionString;
        var store=Store(new Factory(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options));
        var ex=await Assert.ThrowsAsync<InvalidOperationException>(()=>Inspect(store,Member,"DRAINING"));
        Assert.Contains("before connection",ex.Message,StringComparison.Ordinal);
    }
}
