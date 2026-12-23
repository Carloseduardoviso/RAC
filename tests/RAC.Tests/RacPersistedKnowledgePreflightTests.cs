using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPersistedKnowledgePreflightTests
{
    private const string Cc0 = "https://creativecommons.org/publicdomain/zero/1.0/";
    private const string Doi = "10.1234/synthetic-private-marker";
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class ProjectionAudit:DbCommandInterceptor
    {
        public bool KnowledgeRead {get;private set;}
        public bool ExecutionRead {get;private set;}
        public bool RawColumnSelected {get;private set;}
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,CommandEventData eventData,
            InterceptionResult<DbDataReader> result,CancellationToken cancellationToken=default)
        {
            var sql=command.CommandText;
            if(sql.StartsWith("SELECT",StringComparison.OrdinalIgnoreCase))
            {
                if(sql.Contains("FROM [rac].[ResearchKnowledge]",StringComparison.Ordinal))
                {KnowledgeRead=true;RawColumnSelected|=sql.Contains("[Evidence]",StringComparison.Ordinal);}
                if(sql.Contains("FROM [rac].[ResearchQuantitativeExecutions]",StringComparison.Ordinal))
                {ExecutionRead=true;RawColumnSelected|=sql.Contains("[ResultJson]",StringComparison.Ordinal)||sql.Contains("[ParametersJson]",StringComparison.Ordinal);}
            }
            return base.ReaderExecutingAsync(command,eventData,result,cancellationToken);
        }
        public void Reset(){KnowledgeRead=false;ExecutionRead=false;RawColumnSelected=false;}
    }
    private sealed class Fixture:IAsyncDisposable
    {
        public Factory ContextFactory {get;}
        private readonly string catalog="RAC_KNOWLEDGE_PREFLIGHT_TEST_"+Guid.NewGuid().ToString("N");
        public Guid OwnerId {get;}=Guid.NewGuid();
        public Guid SessionId {get;}=Guid.NewGuid();
        public Guid MemoryId {get;private set;}
        public Fixture(ProjectionAudit? audit=null)
        {
            var connection=new SqlConnectionStringBuilder
            {
                DataSource=@"(localdb)\MSSQLLocalDB",
                InitialCatalog=catalog,
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
            }.ConnectionString;
            var builder=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection);
            if(audit is not null)builder.AddInterceptors(audit);
            ContextFactory=new(builder.Options);
        }
        public ClaimsPrincipal Principal(string role=RacRoles.Administrator,Guid? session=null,string scheme="RacSession")=>
            new(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier,OwnerId.ToString()),
                new Claim(ClaimTypes.Role,role),
                new Claim("rac:session-id",(session??SessionId).ToString())],scheme));
        public async Task SeedAsync(string licenseMode="valid",string council="complete")
        {
            var now=DateTimeOffset.UtcNow;
            await using(var db=ContextFactory.CreateDbContext())
            {
                RequireConnection(db);
                Assert.False(await db.Database.CanConnectAsync());
                await db.Database.MigrateAsync();
                await RequireIdentityAsync(db);
                db.Users.Add(new RacUser{Id=OwnerId,UserName="synthetic-owner",NormalizedUserName="SYNTHETIC-OWNER",
                    PasswordHash="synthetic-not-a-credential",Role=RacRoles.Administrator,Enabled=true});
                db.UserSessions.Add(new RacUserSession{Id=SessionId,UserId=OwnerId,ExpiresUtc=now.AddMinutes(15)});
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi=Doi,Title="raw-publication-private-marker",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi=Doi,Category="METHOD",Term="Audit",Evidence="raw-document-private-marker",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                if(licenseMode!="missing")
                    db.ResearchLicenses.Add(License(Cc0,licenseMode switch {"stale"=>now.AddDays(-31),"future"=>now.AddDays(1),_=>now},licenseMode=="tamper"));
                if(licenseMode=="conflict")db.ResearchLicenses.Add(License("https://creativecommons.org/licenses/by/4.0/",now,false));
                await db.SaveChangesAsync();
                MemoryId=await new RacCollectiveMemoryStore(ContextFactory).RegisterAsync("rebeca",knowledge.Id,null,default);
            }
            if(council=="complete"||council=="dissent")
            {
                var reviews=new RacCollectiveMemoryReviewStore(ContextFactory);
                await reviews.RecordAsync(new(MemoryId,"ana","synthetic-review-a",true),default);
                await reviews.RecordAsync(new(MemoryId,"rebeca","synthetic-review-b",true),default);
                await reviews.RecordAsync(new(MemoryId,"carlos","synthetic-review-c",council=="complete"),default);
            }
        }
        private static ResearchLicenseRecord License(string url,DateTimeOffset now,bool tamper)=>new()
        {
            Doi=Doi,Url=url,ContentVersion="vor",ObservedUtc=now,
            EvidenceHash=tamper?new string('A',64):Convert.ToHexString(SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(new[]{url,"vor"})))
        };
        private void RequireConnection(RacDbContext db)
        {
            var cs=new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            Assert.Equal(@"(localdb)\MSSQLLocalDB",cs.DataSource);
            Assert.Equal(catalog,cs.InitialCatalog);
            Assert.StartsWith("RAC_KNOWLEDGE_PREFLIGHT_TEST_",catalog);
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
            await using var db=ContextFactory.CreateDbContext();
            RequireConnection(db);
            if(await db.Database.CanConnectAsync())
            {
                await RequireIdentityAsync(db);
                Assert.True(await db.Database.EnsureDeletedAsync());
                Assert.False(await db.Database.CanConnectAsync());
            }
        }
        public RacPersistedKnowledgePreflight Reader()=>new(ContextFactory);
    }

    [Fact]
    public async Task Declared_source_and_complete_council_never_grant_rights_or_retrieval()
    {
        Assert.True(OperatingSystem.IsWindows());
        await using var fixture=new Fixture();await fixture.SeedAsync();
        var result=await fixture.Reader().InspectAsync(fixture.Principal(),fixture.MemoryId,default);
        Assert.Equal("KNOWLEDGE",result.SourceKind);
        Assert.Equal("REVIEW_COMPLETE",result.RecordedReviewState);
        Assert.Equal("DECLARED_CC0_METADATA",result.LicenseMetadataState);
        Assert.Contains("SCOPE_ACL_REQUIRED",result.Blockers);
        Assert.Contains("ABSTRACT_RIGHTS_REQUIRED",result.Blockers);
        Assert.Contains("AUTHENTICATED_REVIEW_REQUIRED",result.Blockers);
        Assert.Contains("EMBEDDING_RECEIPT_REQUIRED",result.Blockers);
        Assert.False(result.ScopeVerified);Assert.False(result.LicenseVerified);
        Assert.False(result.ReviewerIdentityVerified);Assert.False(result.CanPersistEmbedding);
        Assert.False(result.CanRetrieve);Assert.False(result.TradingAuthorized);
        var json=JsonSerializer.Serialize(result);
        foreach(var marker in new[]{Doi,"raw-publication-private-marker","raw-document-private-marker",Cc0,"synthetic-review-a",
            fixture.OwnerId.ToString(),fixture.SessionId.ToString()})Assert.DoesNotContain(marker,json);
        await using var check=fixture.ContextFactory.CreateDbContext();
        Assert.Equal(1,await check.CollectiveMemory.CountAsync());
        Assert.Equal(3,await check.CollectiveMemoryReviews.CountAsync());
        Assert.Equal(1,await check.ResearchLicenses.CountAsync());
        Assert.False(await check.TestnetOrders.AnyAsync());
    }
    [Fact]
    public async Task Persisted_provenance_projection_never_selects_raw_knowledge_or_execution_columns()
    {
        Assert.True(OperatingSystem.IsWindows());
        var audit=new ProjectionAudit();
        await using var fixture=new Fixture(audit);await fixture.SeedAsync();
        var executionId=new string('A',64);
        await using(var db=fixture.ContextFactory.CreateDbContext())
        {
            db.ResearchQuantitativeExecutions.Add(new ResearchQuantitativeExecutionRecord
            {
                ExecutionId=executionId,ConfigurationId=new string('B',64),SourceSha256=new string('C',64),
                Symbol="ABCUSDT",Month=new DateOnly(2026,5,1),EngineVersion="TEST",
                ParametersJson="{}",ResultJson="{}",RecordedUtc=DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }
        var executionMemory=await new RacCollectiveMemoryStore(fixture.ContextFactory).RegisterAsync("gabriel",null,executionId,default);
        audit.Reset();
        var result=await fixture.Reader().InspectAsync(fixture.Principal(),fixture.MemoryId,default);
        Assert.Equal("KNOWLEDGE",result.SourceKind);
        result=await fixture.Reader().InspectAsync(fixture.Principal(),executionMemory,default);
        Assert.Equal("QUANTITATIVE_EXECUTION",result.SourceKind);
        Assert.Equal("NOT_ABSTRACT_LICENSE_EVIDENCE",result.LicenseMetadataState);
        Assert.True(audit.KnowledgeRead,"Knowledge SELECT was not observed.");Assert.True(audit.ExecutionRead,"Execution SELECT was not observed.");
        Assert.False(audit.RawColumnSelected);Assert.False(result.CanRetrieve);
    }

    [Theory]
    [InlineData("missing","LICENSE_METADATA_MISSING")]
    [InlineData("stale","LICENSE_METADATA_REJECTED")]
    [InlineData("future","LICENSE_METADATA_REJECTED")]
    [InlineData("tamper","LICENSE_METADATA_REJECTED")]
    [InlineData("conflict","LICENSE_METADATA_REJECTED")]
    public async Task Incomplete_or_inconsistent_license_remains_blocked(string mode,string expected)
    {
        Assert.True(OperatingSystem.IsWindows());
        await using var fixture=new Fixture();await fixture.SeedAsync(mode);
        var result=await fixture.Reader().InspectAsync(fixture.Principal(),fixture.MemoryId,default);
        Assert.Equal(expected,result.LicenseMetadataState);
        Assert.False(result.CanPersistEmbedding);Assert.False(result.CanRetrieve);
    }
    [Fact]
    public async Task Owner_role_session_and_cancellation_are_rechecked_before_metadata_read()
    {
        Assert.True(OperatingSystem.IsWindows());
        await using var fixture=new Fixture();await fixture.SeedAsync();
        var reader=fixture.Reader();
        foreach(var principal in new[]{new ClaimsPrincipal(),fixture.Principal(scheme:"Other"),
            fixture.Principal(role:RacRoles.Operator),fixture.Principal(session:Guid.NewGuid())})
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.InspectAsync(principal,fixture.MemoryId,default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.InspectAsync(fixture.Principal(),fixture.MemoryId,new CancellationToken(true)));
        await using var db=fixture.ContextFactory.CreateDbContext();
        var owner=await db.Users.SingleAsync(x=>x.Id==fixture.OwnerId);
        owner.Enabled=false;await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.InspectAsync(fixture.Principal(),fixture.MemoryId,default));
        owner.Enabled=true;await db.SaveChangesAsync();
        var session=await db.UserSessions.SingleAsync(x=>x.Id==fixture.SessionId);
        session.ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(-1);await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.InspectAsync(fixture.Principal(),fixture.MemoryId,default));
    }
    [Fact]
    public async Task Recorded_dissent_and_missing_reference_never_become_retrievable()
    {
        Assert.True(OperatingSystem.IsWindows());
        await using var fixture=new Fixture();await fixture.SeedAsync(council:"dissent");
        var reader=fixture.Reader();
        var dissent=await reader.InspectAsync(fixture.Principal(),fixture.MemoryId,default);
        Assert.Equal("REJECTED",dissent.RecordedReviewState);
        Assert.False(dissent.CanRetrieve);
        var absent=await reader.InspectAsync(fixture.Principal(),Guid.NewGuid(),default);
        Assert.Equal("UNAVAILABLE",absent.SourceKind);
        Assert.False(absent.CanRetrieve);
    }
}
