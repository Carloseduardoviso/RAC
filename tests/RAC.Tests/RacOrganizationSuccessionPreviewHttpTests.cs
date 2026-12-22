using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationSuccessionPreviewHttpTests
{
    [Fact]
    public async Task OwnerOnlyPreviewReturnsMinimalReadOnlyMetadataAndFailsClosedBeforeMigration()
    {
        if(!OperatingSystem.IsWindows())return;
        var cs=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_SUCCESSION_PREVIEW_HTTP_"+
            Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True";
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db=new RacDbContext(options);
        try
        {
            await db.GetService<IMigrator>().MigrateAsync("20261222182415_OrganizationDepartmentRegistry");
            var password=Guid.NewGuid().ToString("N")+"Aa!";
            foreach(var role in new[]{RacRoles.Administrator,RacRoles.Operator,RacRoles.RiskReviewer})
            {
                var user=new RacUser{UserName=role,NormalizedUserName=role.ToUpperInvariant(),Role=role,PasswordHash=""};
                user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,password);
                db.Users.Add(user);
            }
            await db.SaveChangesAsync();
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            await using var app=builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            app.MapRacAgentAuthentication();
            await app.StartAsync();

            const string outgoing="fixture-audit-outgoing";
            const string candidate="fixture-audit-candidate";
            const string child="fixture-audit-child";
            const string path="/api/admin/organization/succession-preview";
            const string route=path+"?outgoingId="+outgoing+"&successorId="+candidate;
            try
            {
                using var client=new HttpClient(new HttpClientHandler{UseCookies=true}){BaseAddress=new Uri(app.Urls.Single())};
                using(var denied=await client.GetAsync(route))Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
                using(var bearer=new HttpClient(new HttpClientHandler{UseCookies=false}){BaseAddress=client.BaseAddress})
                {
                    bearer.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer","isolated-fixture-invalid-token");
                    using var denied=await bearer.GetAsync(route);
                    Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
                }
                client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                foreach(var role in new[]{RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    using var login=await client.PostAsJsonAsync("/api/auth/login",new{UserName=role,Password=password});
                    Assert.Equal(HttpStatusCode.OK,login.StatusCode);
                    using var denied=await client.GetAsync(route);
                    Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                }
                using(var login=await client.PostAsJsonAsync("/api/auth/login",new{UserName=RacRoles.Administrator,Password=password}))
                    Assert.Equal(HttpStatusCode.OK,login.StatusCode);
                using(var unavailable=await client.GetAsync(route))
                {
                    Assert.Equal(HttpStatusCode.ServiceUnavailable,unavailable.StatusCode);
                    Assert.True(unavailable.Headers.CacheControl?.NoStore);
                }

                // Only this disposable LocalDB can receive the additive migrations.
                await db.Database.MigrateAsync();
                RacOrganizationMember Member(string id,string supervisor)=>new(){Id=id,Name="PRIVATE_FIXTURE_NAME",
                    Role="AUDIT",ReportsTo=supervisor,State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
                db.OrganizationMembers.AddRange(Member(outgoing,"carlos"),Member(candidate,"carlos"),Member(child,outgoing));
                db.AgentMessages.Add(new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),
                    Sender=outgoing,Recipient="carlos",Kind="Report",Content="PRIVATE_FIXTURE_MEMORY",CreatedUtc=DateTimeOffset.UtcNow});
                await db.SaveChangesAsync();
                var versions=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id)
                    .Select(x=>new{x.Id,x.Version}).ToListAsync();
                var lifecycleCount=await db.OrganizationLifecycle.CountAsync();

                foreach(var invalid in new[]{path,path+"?outgoingId="+outgoing+"&successorId="+Uri.EscapeDataString("invalid id"),
                    path+"?outgoingId="+new string('a',81)+"&successorId="+candidate,
                    route+"&successorId=another"})
                {
                    using var bad=await client.GetAsync(invalid);
                    Assert.Equal(HttpStatusCode.BadRequest,bad.StatusCode);
                    Assert.True(bad.Headers.CacheControl?.NoStore);
                }
                using(var missing=await client.GetAsync(path+"?outgoingId=missing&successorId="+candidate))
                {
                    Assert.Equal(HttpStatusCode.Conflict,missing.StatusCode);
                    Assert.True(missing.Headers.CacheControl?.NoStore);
                    Assert.DoesNotContain("Unknown outgoing member",await missing.Content.ReadAsStringAsync());
                }

                string digest;
                using(var read=await client.GetAsync(route))
                {
                    Assert.Equal(HttpStatusCode.OK,read.StatusCode);
                    Assert.True(read.Headers.CacheControl?.NoStore);
                    var raw=await read.Content.ReadAsStringAsync();
                    Assert.DoesNotContain("PRIVATE_FIXTURE_NAME",raw);
                    Assert.DoesNotContain("PRIVATE_FIXTURE_MEMORY",raw);
                    Assert.DoesNotContain(child,raw);
                    using var body=JsonDocument.Parse(raw);
                    var root=body.RootElement;
                    Assert.Equal("CONTINUITY_EVIDENCE_REQUIRED",root.GetProperty("reason").GetString());
                    Assert.Equal(outgoing,root.GetProperty("outgoing").GetProperty("memberId").GetString());
                    Assert.Equal(candidate,root.GetProperty("successor").GetProperty("memberId").GetString());
                    Assert.Equal(1,root.GetProperty("proposedReassignmentCount").GetInt32());
                    Assert.Equal(0,root.GetProperty("trainingDeclarationCount").GetInt64());
                    foreach(var flag in new[]{"memoryContinuityVerified","successorHomologated","transferAuthorized",
                        "deactivationAuthorized","activationAuthorized","tradingAuthorized"})
                        Assert.False(root.GetProperty(flag).GetBoolean());
                    Assert.Equal(new[]{"activationAuthorized","deactivationAuthorized","evidenceSha256","latestTrainingDeclarationStatus",
                        "memoryContinuityVerified","outgoing","proposedReassignmentCount","reason","successor","successorHomologated",
                        "tradingAuthorized","trainingDeclarationCount","transferAuthorized"},
                        root.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
                    digest=root.GetProperty("evidenceSha256").GetString()!;
                    Assert.Equal(64,digest.Length);
                }
                using(var noWrite=await client.PostAsJsonAsync(route,new{}))
                    Assert.True(noWrite.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="carlos",Specialist=outgoing,
                    Status="Pending",Description="PRIVATE_FIXTURE_TASK",UpdatedUtc=DateTimeOffset.UtcNow});
                await db.SaveChangesAsync();
                using(var blocked=await client.GetAsync(route))
                {
                    Assert.Equal(HttpStatusCode.OK,blocked.StatusCode);
                    var raw=await blocked.Content.ReadAsStringAsync();
                    Assert.DoesNotContain("PRIVATE_FIXTURE_TASK",raw);
                    using var body=JsonDocument.Parse(raw);
                    var root=body.RootElement;
                    Assert.Equal("DRAIN_REQUIRED",root.GetProperty("reason").GetString());
                    Assert.Equal(1,root.GetProperty("outgoing").GetProperty("pendingTasks").GetInt32());
                    Assert.Equal(0,root.GetProperty("proposedReassignmentCount").GetInt32());
                    Assert.NotEqual(digest,root.GetProperty("evidenceSha256").GetString());
                    Assert.False(root.GetProperty("transferAuthorized").GetBoolean());
                }
                var after=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id)
                    .Select(x=>new{x.Id,x.Version}).ToListAsync();
                Assert.Equal(versions.Select(x=>x.Id),after.Select(x=>x.Id));
                Assert.Equal(versions.Select(x=>Convert.ToHexString(x.Version)),after.Select(x=>Convert.ToHexString(x.Version)));
                Assert.Equal(outgoing,(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==child)).ReportsTo);
                Assert.Equal(lifecycleCount,await db.OrganizationLifecycle.CountAsync());
                Assert.False(await db.AgentCredentials.AnyAsync());
                Assert.False(await db.OrganizationComputeReservations.AnyAsync());
                Assert.False(await db.Orders.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
                Assert.False(await db.OrganizationTrainingAssessments.AnyAsync());
                Assert.Equal(1,await db.AgentMessages.CountAsync());
                Assert.Equal(1,await db.AgentTasks.CountAsync());
            }
            finally{await app.StopAsync();}
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
