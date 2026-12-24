using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

// Test-only contract for inert declarations and local session-bound reviewer receipts.
// No real data/credentials, no operational grants, retrieval or embedding execution.
public sealed class RacKnowledgeAuthorizationReceiptStoreSqlTests
{
    private const string Prefix="RAC_KNOWLEDGE_ACL_TEST_";
    private const string SourceDoi="10.1234/synthetic-acl-private-marker";
    private static readonly string RightsDigest=new('A',64),CustodyDigest=new('B',64);
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class Clock:TimeProvider
    {
        public DateTimeOffset Now=DateTimeOffset.UtcNow;
        public Queue<DateTimeOffset> ScriptedReads{get;}=new();
        public override DateTimeOffset GetUtcNow()=>ScriptedReads.Count==0?Now:Now=ScriptedReads.Dequeue();
    }
    private sealed record Actor(Guid Id,Guid SessionId,string Role,string Name)
    {
        public string PasswordHash=>"synthetic-not-a-password-"+Name;
        public ClaimsPrincipal Principal(string? role=null,Guid? session=null,string scheme="RacSession",string? version=null)
            =>new(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier,Id.ToString("D")),
                new Claim(ClaimTypes.Name,Name),
                new Claim(ClaimTypes.Role,role??Role),
                new Claim("rac:session-id",(session??SessionId).ToString("D")),
                new Claim("rac:password-version",version??Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(PasswordHash))))
            ],scheme));
    }
    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string catalog=Prefix+Guid.NewGuid().ToString("N");
        private readonly Factory factory;
        public Clock Time{get;}=new();
        public Actor Owner{get;}=new(Guid.NewGuid(),Guid.NewGuid(),RacRoles.Administrator,"synthetic-acl-owner");
        public Actor OtherOwner{get;}=new(Guid.NewGuid(),Guid.NewGuid(),RacRoles.Administrator,"synthetic-other-owner");
        public Actor Reviewer{get;}=new(Guid.NewGuid(),Guid.NewGuid(),RacRoles.RiskReviewer,"synthetic-acl-reviewer");
        public Actor OtherReviewer{get;}=new(Guid.NewGuid(),Guid.NewGuid(),RacRoles.RiskReviewer,"synthetic-other-reviewer");
        public Guid MemoryId{get;private set;}
        public Guid ForeignMemoryId{get;private set;}
        public long KnowledgeId{get;private set;}
        public Fixture()
        {
            var connection=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=catalog,
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            factory=new(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options);
        }
        public RacKnowledgeAuthorizationReceiptStore Store()=>new(factory,Time);
        public RacDbContext Db()=>factory.CreateDbContext();
        public RacKnowledgeAuthorizationReceiptStore.Declaration Draft(Guid? memory=null,Guid? reviewer=null,
            string? rights=null,string? custody=null,DateTimeOffset? expiry=null)
            =>new(memory??MemoryId,reviewer??Reviewer.Id,rights??RightsDigest,custody??CustodyDigest,expiry??Time.Now.AddMinutes(10));
        public RacKnowledgeAuthorizationReceiptStore.Review Review(Guid id,Guid? memory=null,string? rights=null,string? custody=null,bool approved=true)
            =>new(id,memory??MemoryId,rights??RightsDigest,custody??CustodyDigest,approved);

        public async Task SeedAsync()
        {
            Assert.True(OperatingSystem.IsWindows());
            long otherKnowledgeId;
            await using(var db=Db())
            {
                RequireConnection(db);
                Assert.False(await db.Database.CanConnectAsync());
                await db.Database.MigrateAsync();
                await RequireIdentityAsync(db);
                foreach(var actor in new[]{Owner,OtherOwner,Reviewer,OtherReviewer})
                {
                    db.Users.Add(new RacUser{Id=actor.Id,UserName=actor.Name,NormalizedUserName=actor.Name.ToUpperInvariant(),
                        PasswordHash=actor.PasswordHash,Role=actor.Role,Enabled=true});
                    db.UserSessions.Add(new RacUserSession{Id=actor.SessionId,UserId=actor.Id,ExpiresUtc=Time.Now.AddHours(1)});
                }
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi=SourceDoi,Title="raw-source-private-marker",AuthorsJson="[]",DiscoveredUtc=Time.Now});
                var a=new ResearchKnowledgeRecord{Doi=SourceDoi,Category="METHOD",Term="Fixture A",Evidence="raw-document-private-marker-a",ExtractedUtc=Time.Now};
                var b=new ResearchKnowledgeRecord{Doi=SourceDoi,Category="METHOD",Term="Fixture B",Evidence="raw-document-private-marker-b",ExtractedUtc=Time.Now};
                db.ResearchKnowledge.AddRange(a,b);
                await db.SaveChangesAsync();
                KnowledgeId=a.Id;otherKnowledgeId=b.Id;
            }
            var registration=new RacCollectiveMemoryStore(factory);
            MemoryId=await registration.RegisterAsync("rebeca",KnowledgeId,null,default);
            ForeignMemoryId=await registration.RegisterAsync("rebeca",otherKnowledgeId,null,default);
            Time.Now=DateTimeOffset.UtcNow.AddSeconds(1);
        }

        private void RequireConnection(RacDbContext db)
        {
            var cs=new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            Assert.Equal(@"(localdb)\MSSQLLocalDB",cs.DataSource);
            Assert.Equal(catalog,cs.InitialCatalog);
            Assert.StartsWith(Prefix,catalog);
            Assert.True(cs.IntegratedSecurity);
        }
        private async Task RequireIdentityAsync(RacDbContext db)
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
        public async ValueTask DisposeAsync()
        {
            await using var db=Db();
            RequireConnection(db);
            if(await db.Database.CanConnectAsync())
            {
                await RequireIdentityAsync(db);
                Assert.True(await db.Database.EnsureDeletedAsync());
                Assert.False(await db.Database.CanConnectAsync());
            }
        }
        public async Task AssertNoOperationalEffectsAsync()
        {
            await using var db=Db();
            Assert.Equal(2,await db.CollectiveMemory.CountAsync());
            Assert.Equal(2,await db.ResearchKnowledge.CountAsync());
            Assert.Empty(await db.CollectiveMemoryReviews.ToArrayAsync());
            Assert.Empty(await db.ResearchLicenses.ToArrayAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
    }

    // A local session-bound declaration/receipt never establishes actual source rights.
    private static void Blocked(object value,Fixture f,string status)
    {
        using var doc=JsonDocument.Parse(JsonSerializer.Serialize(value));
        var root=doc.RootElement;
        Assert.Equal(status,root.GetProperty("Status").GetString());
        foreach(var flag in new[]{"ScopeVerified","LicenseVerified","ReviewerIdentityVerified","CanPersistEmbedding","CanRetrieve","TradingAuthorized"})
            Assert.Equal(JsonValueKind.False,root.GetProperty(flag).ValueKind);
        var json=root.GetRawText();
        foreach(var marker in new[]{SourceDoi,"raw-source-private-marker","raw-document-private-marker",RightsDigest,CustodyDigest,
            f.Owner.Name,f.Reviewer.Name,f.Owner.Id.ToString("D"),f.Owner.SessionId.ToString("D"),
            f.Reviewer.Id.ToString("D"),f.Reviewer.SessionId.ToString("D"),f.MemoryId.ToString("D"),f.ForeignMemoryId.ToString("D")})
            Assert.DoesNotContain(marker,json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Persists_local_declaration_and_distinct_reviewer_receipt_but_all_authority_remains_false()
    {
        await using var f=new Fixture();await f.SeedAsync();
        var declaration=await f.Store().CreateAsync(f.Owner.Principal(),f.Draft(),default);
        Assert.NotEqual(Guid.Empty,declaration.Id);
        Blocked(declaration,f,"DECLARED_AWAITING_REVIEW");
        var fresh=await f.Store().InspectAsync(f.Owner.Principal(),declaration.Id,f.MemoryId,default);
        Blocked(fresh,f,"DECLARED_AWAITING_REVIEW");
        var review=await f.Store().ReviewAsync(f.Reviewer.Principal(),f.Review(declaration.Id),default);
        Blocked(review,f,"DECLARED_REVIEW_RECORDED");
        Blocked(await f.Store().InspectAsync(f.Owner.Principal(),declaration.Id,f.MemoryId,default),f,"DECLARED_REVIEW_RECORDED");
        await f.AssertNoOperationalEffectsAsync();
    }

    [Fact]
    public async Task Foreign_owner_memory_reviewer_session_and_role_never_cross_declaration_boundary()
    {
        await using var f=new Fixture();await f.SeedAsync();var store=f.Store();
        var draft=await store.CreateAsync(f.Owner.Principal(),f.Draft(),default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.InspectAsync(f.OtherOwner.Principal(),draft.Id,f.MemoryId,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.InspectAsync(f.Owner.Principal(),draft.Id,f.ForeignMemoryId,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.RevokeAsync(f.OtherOwner.Principal(),draft.Id,f.MemoryId,default));
        foreach(var principal in new[]{new ClaimsPrincipal(),f.Owner.Principal(),f.OtherReviewer.Principal(),
            f.Reviewer.Principal(role:RacRoles.Operator),f.Reviewer.Principal(session:f.OtherReviewer.SessionId),
            f.Reviewer.Principal(scheme:"Other"),f.Reviewer.Principal(version:new string('A',44))})
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ReviewAsync(principal,f.Review(draft.Id),default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id,memory:f.ForeignMemoryId),default));
        Blocked(await store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,"DECLARED_AWAITING_REVIEW");
        await f.AssertNoOperationalEffectsAsync();
    }

    [Fact]
    public async Task Missing_or_conflicting_declared_rights_custody_expiry_and_review_digest_are_rejected()
    {
        await using var f=new Fixture();await f.SeedAsync();var store=f.Store();
        foreach(var draft in new[]{f.Draft(rights:""),f.Draft(custody:""),f.Draft(rights:new string('a',64)),
            f.Draft(custody:"raw-private"),f.Draft(expiry:f.Time.Now.AddSeconds(-1)),f.Draft(expiry:f.Time.Now.AddMinutes(16))})
            await Assert.ThrowsAsync<ArgumentException>(()=>store.CreateAsync(f.Owner.Principal(),draft,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.CreateAsync(f.Owner.Principal(),f.Draft(reviewer:f.Owner.Id),default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.CreateAsync(f.Owner.Principal(),f.Draft(reviewer:f.OtherOwner.Id),default));
        var valid=await store.CreateAsync(f.Owner.Principal(),f.Draft(),default);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.CreateAsync(f.Owner.Principal(),f.Draft(),default));
        foreach(var review in new[]{f.Review(valid.Id,rights:new string('C',64)),f.Review(valid.Id,custody:new string('D',64))})
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ReviewAsync(f.Reviewer.Principal(),review,default));
        Blocked(await store.InspectAsync(f.Owner.Principal(),valid.Id,f.MemoryId,default),f,"DECLARED_AWAITING_REVIEW");
        await f.AssertNoOperationalEffectsAsync();
    }

    [Fact]
    public async Task Revocation_and_recorded_rejection_are_terminal_no_candidate_can_resurrect()
    {
        await using var f=new Fixture();await f.SeedAsync();var store=f.Store();
        var draft=await store.CreateAsync(f.Owner.Principal(),f.Draft(),default);
        Blocked(await store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id,approved:false),default),f,"DECLARED_REVIEW_REJECTED");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id),default));
        Blocked(await store.RevokeAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,"REVOKED");
        Blocked(await f.Store().InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,"REVOKED");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id),default));
        await f.AssertNoOperationalEffectsAsync();
    }

    [Fact]
    public async Task Expired_declaration_and_revoked_reviewer_session_are_fail_closed()
    {
        await using var f=new Fixture();await f.SeedAsync();var store=f.Store();
        var draft=await store.CreateAsync(f.Owner.Principal(),f.Draft(expiry:f.Time.Now.AddMinutes(2)),default);
        await store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id),default);
        await using(var db=f.Db())
        {
            var session=await db.UserSessions.SingleAsync(x=>x.Id==f.Reviewer.SessionId);
            session.ExpiresUtc=f.Time.Now.AddSeconds(-1);await db.SaveChangesAsync();
        }
        Blocked(await store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,"REVIEWER_UNAVAILABLE");
        f.Time.Now=f.Time.Now.AddMinutes(3);
        Blocked(await store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,"EXPIRED");
        await f.AssertNoOperationalEffectsAsync();
    }

    [Fact]
    public async Task Metadata_drift_and_owner_session_revocation_close_the_candidate()
    {
        await using var f=new Fixture();await f.SeedAsync();var store=f.Store();
        var draft=await store.CreateAsync(f.Owner.Principal(),f.Draft(),default);
        await using(var db=f.Db())
        {
            var source=await db.ResearchKnowledge.SingleAsync(x=>x.Id==f.KnowledgeId);
            source.ExtractedUtc=source.ExtractedUtc.AddMilliseconds(-1);await db.SaveChangesAsync();
        }
        Blocked(await store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,"STALE_SOURCE");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id),default));
        await using(var db=f.Db())
        {
            var session=await db.UserSessions.SingleAsync(x=>x.Id==f.Owner.SessionId);
            db.UserSessions.Remove(session);await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,new CancellationToken(true)));
        await f.AssertNoOperationalEffectsAsync();
    }
    [Fact]
    public async Task Schema_is_append_only_and_refuses_rollback_when_evidence_exists()
    {
        await using var f=new Fixture();await f.SeedAsync();
        var store=f.Store();var draft=await store.CreateAsync(f.Owner.Principal(),f.Draft(),default);
        await store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id),default);
        await using(var db=f.Db())
        {
            Assert.Contains("20261223172000_KnowledgeAclReceipts",await db.Database.GetAppliedMigrationsAsync());
            Assert.False(db.Database.HasPendingModelChanges());
            foreach(var sql in new[]{
                "UPDATE [rac_ai].[KnowledgeAclDeclarations] SET [ExpiresUtc]=[ExpiresUtc]",
                "DELETE FROM [rac_ai].[KnowledgeAclDeclarations]",
                "UPDATE [rac_ai].[KnowledgeAclReceiptEvents] SET [RecordedUtc]=[RecordedUtc]",
                "DELETE FROM [rac_ai].[KnowledgeAclReceiptEvents]"})
                await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql));
            var migrator=db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            await Assert.ThrowsAsync<SqlException>(()=>migrator.MigrateAsync("20261223160000_LocalModelDraftRevision"));
        }
        Blocked(await store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,"DECLARED_REVIEW_RECORDED");
        await f.AssertNoOperationalEffectsAsync();
    }

    [Fact]
    public async Task Concurrent_duplicate_declarations_are_serialized_and_only_one_candidate_is_persisted()
    {
        await using var f=new Fixture();await f.SeedAsync();
        var results=await Task.WhenAll(Enumerable.Range(0,4).Select(async _=>
        {
            try{return (await f.Store().CreateAsync(f.Owner.Principal(),f.Draft(),default)).Id;}
            catch(InvalidOperationException){return Guid.Empty;}
        }));
        var winner=Assert.Single(results,x=>x!=Guid.Empty);
        Blocked(await f.Store().InspectAsync(f.Owner.Principal(),winner,f.MemoryId,default),f,"DECLARED_AWAITING_REVIEW");
        await f.AssertNoOperationalEffectsAsync();
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Expiry_crossing_during_inspection_is_rechecked_at_return_boundary(bool declarationExpires)
    {
        await using var f=new Fixture();await f.SeedAsync();var store=f.Store();
        var boundary=f.Time.Now.AddMinutes(2);
        var draft=await store.CreateAsync(f.Owner.Principal(),f.Draft(expiry:declarationExpires?boundary:boundary.AddMinutes(5)),default);
        await store.ReviewAsync(f.Reviewer.Principal(),f.Review(draft.Id),default);
        if(!declarationExpires)
        {
            await using var db=f.Db();
            var session=await db.UserSessions.SingleAsync(x=>x.Id==f.Reviewer.SessionId);
            session.ExpiresUtc=boundary;await db.SaveChangesAsync();
        }
        var before=boundary.AddMilliseconds(-1);
        f.Time.ScriptedReads.Enqueue(before); // initial owner session revalidation
        f.Time.ScriptedReads.Enqueue(before); // first consistent metadata read
        f.Time.ScriptedReads.Enqueue(boundary); // response/commit boundary
        Blocked(await store.InspectAsync(f.Owner.Principal(),draft.Id,f.MemoryId,default),f,
            declarationExpires?"EXPIRED":"REVIEWER_UNAVAILABLE");
        await f.AssertNoOperationalEffectsAsync();
    }
    [Fact]
    public async Task Revocation_at_transaction_commit_boundary_rolls_back_inert_declaration()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();
        await f.SeedAsync();
        var checks=0;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store().CreateAsync(
            f.Owner.Principal(),f.Draft(),default,()=>++checks==1));
        Assert.Equal(2,checks);
        await using var db=f.Db();
        Assert.Empty(await db.Set<RacKnowledgeAclDeclaration>().ToArrayAsync());
        Assert.Empty(await db.Set<RacKnowledgeAclReceiptEvent>().ToArrayAsync());
        await f.AssertNoOperationalEffectsAsync();
    }
}
