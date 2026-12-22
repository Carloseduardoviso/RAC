using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPatrimonialSimulationHttpTests
{
    [Fact]
    public async Task StatelessSimulationRequiresOwnerCsrfStrictBodyAndNeverWritesFinancialRecords()
    {
        if(!OperatingSystem.IsWindows())return;
        const string password="synthetic-patrimonial-fixture-only";
        var cs=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_PATRIMONIAL_HTTP_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            foreach(var fixture in new[]{("owner",RacRoles.Administrator),("operator",RacRoles.Operator)})
            {
                var user=new RacUser{Id=Guid.NewGuid(),UserName=fixture.Item1,NormalizedUserName=fixture.Item1.ToUpperInvariant(),
                    Role=fixture.Item2,PasswordHash=""};
                user.PasswordHash=new PasswordHasher<RacUser>().HashPassword(user,password);
                db.Users.Add(user);
            }
            await db.SaveChangesAsync();
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            await using var app=builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            app.MapRacPatrimonialSimulation();
            await app.StartAsync();
            try
            {
                const string path="/api/admin/patrimonial-simulation";
                var request=RacPatrimonialSimulationTests.Fixture();
                HttpClient Client()=>new(new HttpClientHandler{UseCookies=true}){BaseAddress=new Uri(app.Urls.Single())};
                using var anonymous=Client();
                anonymous.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                using(var denied=await anonymous.PostAsJsonAsync(path,request))Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
                using var owner=Client();using var operatorClient=Client();
                async Task Login(HttpClient c,string name)
                {
                    c.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                    using var login=await c.PostAsJsonAsync("/api/auth/login",new{userName=name,password});
                    Assert.Equal(HttpStatusCode.OK,login.StatusCode);
                }
                await Login(owner,"owner");await Login(operatorClient,"operator");
                using(var denied=await operatorClient.PostAsJsonAsync(path,request))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using(var denied=await owner.PostAsJsonAsync(path,request))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,new[]{"1","1"});
                using(var denied=await owner.PostAsJsonAsync(path,request))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                using(var result=await owner.PostAsJsonAsync(path,request))
                {
                    Assert.Equal(HttpStatusCode.OK,result.StatusCode);
                    Assert.True(result.Headers.CacheControl!.NoStore);
                    using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync());
                    Assert.Equal("SYNTHETIC_PAPER",json.RootElement.GetProperty("mode").GetString());
                    Assert.Equal("SIMULATION_ONLY",json.RootElement.GetProperty("status").GetString());
                    Assert.Equal(2,json.RootElement.GetProperty("goals").GetArrayLength());
                    Assert.False(json.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    Assert.False(json.RootElement.GetProperty("realBalancesVerified").GetBoolean());
                    Assert.False(json.RootElement.TryGetProperty("ownerId",out _));
                }
                using(var invalid=await owner.PostAsJsonAsync(path,request with{Mode="REAL"}))
                    Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
                using(var invalid=await owner.PostAsJsonAsync(path+"?ownerId=spoof",request))
                    Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
                var payload=JsonSerializer.Serialize(request,new JsonSerializerOptions(JsonSerializerDefaults.Web));
                foreach(var bad in new[]{payload[..^1]+",\"ownerId\":\"spoof\"}",payload[..^1]+",\"mode\":\"REAL\"}",
                    payload.Replace("\"ledgerSettledCash\":1000","\"ledgerSettledCash\":1000,\"secret\":\"synthetic-marker\"")})
                {
                    using var invalid=await owner.PostAsync(path,new StringContent(bad,Encoding.UTF8,"application/json"));
                    Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
                }
                using(var invalid=await owner.PostAsync(path,new StringContent(new string('x',65537),Encoding.UTF8,"application/json")))
                    Assert.Equal(HttpStatusCode.RequestEntityTooLarge,invalid.StatusCode);
                using(var chunked=new OversizeChunkedContent())
                using(var invalid=await owner.PostAsync(path,chunked))
                    Assert.Equal(HttpStatusCode.RequestEntityTooLarge,invalid.StatusCode);
                using(var invalid=await owner.PostAsync(path,new StringContent(payload,Encoding.UTF8,"text/plain")))
                    Assert.Equal(HttpStatusCode.UnsupportedMediaType,invalid.StatusCode);
                using(var invalid=await owner.GetAsync(path))Assert.Contains(invalid.StatusCode,new[]{HttpStatusCode.MethodNotAllowed,HttpStatusCode.Forbidden});
                Assert.Equal(0,await db.BrokerAccountMetadata.CountAsync());
                Assert.Equal(0,await db.MarketQuotes.CountAsync());
                Assert.Equal(0,await db.TestnetOrders.CountAsync());
            }
            finally{await app.StopAsync();}
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
    private sealed class OversizeChunkedContent : HttpContent
    {
        public OversizeChunkedContent()=>Headers.ContentType=new("application/json");
        protected override bool TryComputeLength(out long length){length=0;return false;}
        protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>
            stream.WriteAsync(new byte[65537],0,65537);
    }
}
