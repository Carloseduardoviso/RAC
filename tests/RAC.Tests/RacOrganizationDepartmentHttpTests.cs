using System.Net;
using System.Net.Http.Json;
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

public sealed class RacOrganizationDepartmentHttpTests
{
    [Fact]
    public async Task OnlyOwnerCanReadDepartmentMetadataWithoutChangingPermissions()
    {
        if(!OperatingSystem.IsWindows())return;
        var cs=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_DEPARTMENT_HTTP_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True";
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db=new RacDbContext(options);
        try
        {
            await db.GetService<IMigrator>().MigrateAsync("20261222181839_OrganizationLeadershipDemandEvidence");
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
            try
            {
                using var scope=app.Services.CreateScope();
                var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
                var store=new RacOrganizationDepartmentStore(factory);

                using var client=new HttpClient(new HttpClientHandler{UseCookies=true}){BaseAddress=new Uri(app.Urls.Single())};
                const string route="/api/admin/organization/departments";
                using(var denied=await client.GetAsync(route))Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
                client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                foreach(var role in new[]{RacRoles.Operator,RacRoles.RiskReviewer})
                {
                    using var login=await client.PostAsJsonAsync("/api/auth/login",new {UserName=role,Password=password});
                    Assert.Equal(HttpStatusCode.OK,login.StatusCode);
                    using var denied=await client.GetAsync(route);
                    Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                }
                using(var login=await client.PostAsJsonAsync("/api/auth/login",new {UserName=RacRoles.Administrator,Password=password}))
                    Assert.Equal(HttpStatusCode.OK,login.StatusCode);
                using(var unavailable=await client.GetAsync(route))
                {
                    Assert.Equal(HttpStatusCode.ServiceUnavailable,unavailable.StatusCode);
                    Assert.True(unavailable.Headers.CacheControl?.NoStore);
                }
                // Apply the new migration to this disposable SQL database only.
                await db.GetService<IMigrator>().MigrateAsync("20261222182415_OrganizationDepartmentRegistry");
                Assert.True(await store.CreateAsync("research","Research",["MARKET_DISCOVERY"],default));
                Assert.True(await store.AssignAsync("daniel","research",null,default));
                using var reply=await client.GetAsync(route);
                Assert.Equal(HttpStatusCode.OK,reply.StatusCode);
                Assert.True(reply.Headers.CacheControl?.NoStore);
                using var body=JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
                var root=body.RootElement;
                Assert.False(root.GetProperty("registrationAuthorized").GetBoolean());
                Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
                var view=root.GetProperty("departments").EnumerateArray().Single();
                Assert.Equal("research",view.GetProperty("department").GetProperty("id").GetString());
                Assert.Equal("daniel",view.GetProperty("memberIds").EnumerateArray().Single().GetString());
                Assert.Equal(2,await db.OrganizationDepartmentEvents.CountAsync());
                Assert.Equal("rebeca",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id=="daniel")).ReportsTo);
                Assert.False(await db.Orders.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
            }
            finally{await app.StopAsync();}
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
