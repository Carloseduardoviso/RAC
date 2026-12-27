using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacUniversityLeadershipProposalReceiptHttpTests
{
    private const string Path="/api/admin/university/leadership-proposal-receipts";
    private const string DemandPath="/api/admin/university/leadership-demand-receipts";
    private const string DemandBody="{\"maxDirectReports\":1,\"maxOutstandingTasks\":10,\"captureAcknowledged\":true}";
    private const string Earlier="20261222184309_OrganizationTrainingAssessmentAudit";
    private const string ProposedId="virtual-quant-owner-fixture";
    private sealed class ExpireDuringArchive:DbCommandInterceptor
    {
        public bool Armed;
        public bool Hit;
        private async Task DelayAsync(DbCommand command,CancellationToken ct)
        {
            if(Armed&&command.CommandText.Contains("INSERT INTO [rac].[OrganizationLeadershipProposalEvidence]",StringComparison.Ordinal))
            {
                Armed=false;Hit=true;
                await Task.Delay(TimeSpan.FromSeconds(7),ct);
            }
        }
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken ct=default)
        {await DelayAsync(command,ct);return result;}
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<int> result,CancellationToken ct=default)
        {await DelayAsync(command,ct);return result;}
    }
    private sealed class Fixture:IAsyncDisposable
    {
        readonly DbContextOptions<RacDbContext> options;
        readonly string password=Guid.NewGuid().ToString("N")+"Aa!";
        public WebApplication App{get;}
        public Guid OwnerId{get;}
        private Fixture(DbContextOptions<RacDbContext> options,WebApplication app,Guid owner)
        {this.options=options;App=app;OwnerId=owner;}
        public RacDbContext Context()=>new(options);
        public static async Task<Fixture> CreateAsync(bool latest=true,ExpireDuringArchive? expiry=null)
        {
            var cs=new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_LEADERSHIP_PROPOSAL_HTTP_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15}.ConnectionString;
            var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var builder=WebApplication.CreateBuilder();builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>{o.UseSqlServer(cs);if(expiry is not null)o.AddInterceptors(expiry);});
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);builder.Services.AddRacAgentAuthentication();
            var app=builder.Build();app.UseRacSecurity();app.MapRacAuthentication();app.MapRacAgentAuthentication();
            var fixture=new Fixture(options,app,Guid.NewGuid());
            try
            {
                await using var db=new RacDbContext(options);
                if(latest)await db.Database.MigrateAsync();else await db.GetService<IMigrator>().MigrateAsync(Earlier);
                foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    var user=new RacUser{Id=role==RacRoles.Administrator?fixture.OwnerId:Guid.NewGuid(),UserName=role,
                        NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,fixture.password);db.Users.Add(user);
                }
                await db.SaveChangesAsync();
                await new RacOrganizationDepartmentStore(app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>())
                    .CreateAsync("quant-planning","Fixture dept",["LEAD_QUANTITATIVE"],default);
                await app.StartAsync();return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public HttpClient Client()=>new(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(App.Urls.Single())};
        public async Task<HttpClient> LoginAsync(string role)
        {
            var client=Client();using var request=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login");
            request.Headers.Add(RacAuthentication.CsrfHeader,"1");request.Content=JsonContent.Create(new{UserName=role,Password=password});
            using var response=await client.SendAsync(request);Assert.Equal(HttpStatusCode.OK,response.StatusCode);return client;
        }
        public async ValueTask DisposeAsync()
        {
            try{await App.StopAsync();}
            finally{await App.DisposeAsync();await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();}
        }
    }

    private static async Task<JsonElement> Call(HttpClient client,HttpStatusCode status,string target=Path,string? body=null,string[]? csrf=null,
        string mediaType="application/json",bool includeCsrf=true)
    {
        var absolute=client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target;
        using var request=new HttpRequestMessage(HttpMethod.Post,new Uri(absolute,new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
        if(includeCsrf)request.Headers.TryAddWithoutValidation(RacAuthentication.CsrfHeader,csrf??["1"]);
        if(body is not null)request.Content=new StringContent(body,Encoding.UTF8,mediaType);
        using var response=await client.SendAsync(request);Assert.Equal(status,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);var text=await response.Content.ReadAsStringAsync();
        if(status!=HttpStatusCode.OK){Assert.True(string.IsNullOrWhiteSpace(text));return default;}
        using var doc=JsonDocument.Parse(text);return doc.RootElement.Clone();
    }
    private static string Body(string demand,string supervisor="rebeca",string role="LEAD_QUANTITATIVE")
        =>JsonSerializer.Serialize(new{id=ProposedId,name="Private fixture proposed name",role,departmentId="quant-planning",
            reportsTo=supervisor,maxDirectReports=1,maxOutstandingTasks=10,demandEvidenceSha256=demand,captureAcknowledged=true});

    private static async Task<string> Demand(HttpClient owner)
    {
        var response=await Call(owner,HttpStatusCode.OK,DemandPath,DemandBody);
        Assert.True(response.GetProperty("overloadedLeaderCount").GetInt32()>0);
        return response.GetProperty("evidenceSha256").GetString()!;
    }

    private static string Check(JsonElement result,string demand,bool? created=null)
    {
        Assert.Equal(new[]{"activationAuthorized","created","demandEvidenceSha256","executionAuthorized","independentEvidenceVerified",
            "proposalSha256","proposedMemberId","registrationAuthorized","state","tradingAuthorized"},
            result.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
        Assert.Equal("PENDING_HOMOLOGATION",result.GetProperty("state").GetString());
        Assert.Equal(demand,result.GetProperty("demandEvidenceSha256").GetString());
        Assert.Equal(ProposedId,result.GetProperty("proposedMemberId").GetString());
        if(created.HasValue)Assert.Equal(created.Value,result.GetProperty("created").GetBoolean());
        foreach(var flag in new[]{"activationAuthorized","executionAuthorized","independentEvidenceVerified","registrationAuthorized","tradingAuthorized"})
            Assert.False(result.GetProperty(flag).GetBoolean());
        foreach(var forbidden in new[]{"Private fixture proposed name","EvidenceJson","RolesJson","Supervisor","sessionId","PasswordHash","credential","rebeca"})
            Assert.DoesNotContain(forbidden,result.GetRawText(),StringComparison.OrdinalIgnoreCase);
        var digest=result.GetProperty("proposalSha256").GetString()!;
        Assert.Matches("^[0-9A-F]{64}$",digest);
        return digest;
    }

    private static async Task AssertOnlyArchive(Fixture fixture,int expectedProposals)
    {
        await using var db=fixture.Context();
        Assert.Equal(expectedProposals,await db.OrganizationLeadershipProposalEvidence.CountAsync());
        Assert.Equal(21,await db.OrganizationMembers.CountAsync());
        Assert.Equal(21,await db.OrganizationLifecycle.CountAsync());
        Assert.Empty(await db.OrganizationComputeReservations.ToListAsync());
        Assert.Empty(await db.AgentCredentials.ToListAsync());
        Assert.Empty(await db.OrganizationHumanApprovals.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());
        Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Authenticated_demand_to_proposal_archive_is_idempotent_and_lifecycle_review_only()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var demand=await Demand(owner);
        var body=Body(demand);
        var responses=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Call(owner,HttpStatusCode.OK,body:body)));
        Assert.Single(responses,x=>x.GetProperty("created").GetBoolean());
        var digest=Check(responses[0],demand);
        Assert.All(responses,x=>Assert.Equal(digest,Check(x,demand)));
        Assert.Equal(digest,Check(await Call(owner,HttpStatusCode.OK,body:body),demand,false));
        await AssertOnlyArchive(fixture,1);
        var factory=fixture.App.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
        var lifecycle=new RacOrganizationLifecycleReviewReader(factory);
        var review=await lifecycle.InspectAsync(digest,default);
        Assert.Equal("CURRENT_PROPOSAL_ONLY",review.Status);
        Assert.False(review.RegistrationAuthorized);Assert.False(review.ExecutionAuthorized);
        Assert.False(review.ActivationAuthorized);Assert.False(review.TradingAuthorized);
        await using(var db=fixture.Context())
        {
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="fixture",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        Assert.Equal("STALE_DEMAND",(await lifecycle.InspectAsync(digest,default)).Status);
        await Call(owner,HttpStatusCode.ServiceUnavailable,body:body);
        await AssertOnlyArchive(fixture,1);
    }

    [Fact]
    public async Task Owner_policy_and_strict_transport_prevent_unapproved_or_ambiguous_capture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var demand=await Demand(owner);var body=Body(demand);
        using(var anon=fixture.Client())await Call(anon,HttpStatusCode.Unauthorized,body:body);
        using(var op=await fixture.LoginAsync(RacRoles.Operator))await Call(op,HttpStatusCode.Forbidden,body:body);
        using(var reviewer=await fixture.LoginAsync(RacRoles.RiskReviewer))await Call(reviewer,HttpStatusCode.Forbidden,body:body);
        await Call(owner,HttpStatusCode.Forbidden,body:body,includeCsrf:false);
        await Call(owner,HttpStatusCode.BadRequest,body:body.Replace("\"captureAcknowledged\":true","\"captureAcknowledged\":false"));
        await Call(owner,HttpStatusCode.BadRequest,body:body.Insert(1,"\"approval\":true,"));
        await Call(owner,HttpStatusCode.BadRequest,body:body.Insert(1,"\"id\":\"virtual-other\","));
        await Call(owner,HttpStatusCode.BadRequest,body:body.Replace("\"maxDirectReports\":1","\"maxDirectReports\":1e0"));
        await Call(owner,HttpStatusCode.BadRequest,body:body.Replace(demand,demand.ToLowerInvariant()));
        await Call(owner,HttpStatusCode.BadRequest,body:body,mediaType:"text/plain");
        await Call(owner,HttpStatusCode.BadRequest,Path+"?extra=1",body);
        await Call(owner,HttpStatusCode.ServiceUnavailable,body:Body(demand,role:"LEAD_UNKNOWN"));
        await AssertOnlyArchive(fixture,0);
    }

    [Fact]
    public async Task Expiring_owner_session_during_archive_write_rolls_back_evidence()
    {
        if(!OperatingSystem.IsWindows())return;
        var expiry=new ExpireDuringArchive();
        await using var fixture=await Fixture.CreateAsync(expiry:expiry);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var demand=await Demand(owner);
        await using(var db=fixture.Context())
        {
            var session=await db.UserSessions.SingleAsync(x=>x.UserId==fixture.OwnerId);
            session.ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(5);
            await db.SaveChangesAsync();
        }
        expiry.Armed=true;
        await Call(owner,HttpStatusCode.Forbidden,body:Body(demand));
        Assert.True(expiry.Hit);
        await AssertOnlyArchive(fixture,0);
    }

    [Fact]
    public async Task Missing_proposal_schema_and_revoked_session_do_not_capture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync(latest:false);
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var demand=await Demand(owner);
        await Call(owner,HttpStatusCode.ServiceUnavailable,body:Body(demand));
        await using(var db=fixture.Context())await db.Database.MigrateAsync();
        await using(var db=fixture.Context())await db.UserSessions.Where(x=>x.UserId==fixture.OwnerId).ExecuteDeleteAsync();
        await Call(owner,HttpStatusCode.Unauthorized,body:Body(demand));
        await AssertOnlyArchive(fixture,0);
    }

    [Fact]
    public async Task Proposal_archive_capacity_and_oversized_demand_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var demand=await Demand(owner);
        await using(var db=fixture.Context())
        {
            await db.Database.ExecuteSqlRawAsync("INSERT INTO rac.AgentTasks (Id,Leader,Specialist,Description,Status,Attempts,UpdatedUtc) SELECT TOP (501) NEWID(),'rebeca','daniel','fixture','Pending',0,SYSUTCDATETIME() FROM sys.all_objects a CROSS JOIN sys.all_objects b");
            Assert.Equal(501,await db.AgentTasks.CountAsync());
        }
        await Call(owner,HttpStatusCode.ServiceUnavailable,body:Body(demand));
        await AssertOnlyArchive(fixture,0);
        await using(var db=fixture.Context())await db.AgentTasks.ExecuteDeleteAsync();
        await using(var db=fixture.Context())
        {
            db.OrganizationLeadershipProposalEvidence.AddRange(Enumerable.Range(1,500).Select(i=>new RacOrganizationLeadershipProposalEvidence{
                ProposalSha256=i.ToString("X64"),DemandEvidenceSha256=demand,ProposedMemberId="virtual-fixture-"+i,
                State="PENDING_HOMOLOGATION",EvidenceJson="{}",RecordedUtc=DateTimeOffset.UtcNow.AddMinutes(-1)}));
            await db.SaveChangesAsync();
        }
        await Call(owner,HttpStatusCode.ServiceUnavailable,body:Body(demand));
        await AssertOnlyArchive(fixture,500);
    }

    [Fact]
    public async Task Valid_digest_with_impossible_archive_timestamp_is_not_reused()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        using var owner=await fixture.LoginAsync(RacRoles.Administrator);
        var demand=await Demand(owner);
        await using(var db=fixture.Context())
        {
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var request=new RacOrganizationLeadershipProposalReader.Request(ProposedId,"Private fixture proposed name",
                "LEAD_QUANTITATIVE","quant-planning","rebeca",1,10,demand);
            var (proposal,json)=await RacOrganizationLeadershipProposalReader.ReadWithinTransactionAsync(db,request,default);
            db.OrganizationLeadershipProposalEvidence.Add(new RacOrganizationLeadershipProposalEvidence{
                ProposalSha256=proposal.ProposalSha256,DemandEvidenceSha256=demand,ProposedMemberId=ProposedId,
                State=proposal.State,EvidenceJson=json,RecordedUtc=DateTimeOffset.UtcNow.AddDays(-1)});
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        await Call(owner,HttpStatusCode.ServiceUnavailable,body:Body(demand));
        await AssertOnlyArchive(fixture,1);
    }
}