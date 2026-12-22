using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Net.Http.Json;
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

public sealed class BrokerAccountMetadataHttpTests
{
    [Fact]
    public async Task Metadata_api_enforces_wallet_owner_csrf_scope_and_version_without_provider_calls()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cs=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_BROKER_METADATA_HTTP_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        var ownerA=Guid.NewGuid(); var ownerB=Guid.NewGuid();
        var testnetId=Guid.NewGuid();
        const string password="synthetic-broker-http-fixture-only";
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var hasher=new PasswordHasher<RacUser>();
            foreach(var fixture in new[]
            {
                (ownerA,"owner-a",RacRoles.Administrator),
                (ownerB,"owner-b",RacRoles.Administrator),
                (Guid.NewGuid(),"operator",RacRoles.Operator),
                (Guid.NewGuid(),"reviewer",RacRoles.RiskReviewer)
            })
            {
                var user=new RacUser{Id=fixture.Item1,UserName=fixture.Item2,
                    NormalizedUserName=fixture.Item2.ToUpperInvariant(),Role=fixture.Item3,PasswordHash=""};
                user.PasswordHash=hasher.HashPassword(user,password);
                db.Users.Add(user);
            }
            var now=DateTimeOffset.UtcNow;
            db.BrokerAccountMetadata.Add(new BrokerAccountMetadataRecord
            {
                AccountId=testnetId,OwnerId=ownerA,Provider="BINANCE",Environment=BrokerEnvironment.Testnet,
                DisplayName="Legacy-disabled",ReferenceCurrency="BRL",State=BrokerAccountState.Disabled,
                CreatedUtc=now,UpdatedUtc=now
            });
            await db.SaveChangesAsync();

            using var handler=new NoProviderCalls();
            using var providerHttp=new HttpClient(handler){BaseAddress=new Uri("https://data-api.binance.vision/")};
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddSingleton(new BinancePublicMarketClient(providerHttp));
            builder.Services.AddBrokerAccountMetadata();
            builder.Services.AddSingleton<RacMarketDataService>();
            await using var app=builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            app.MapBrokerAccountMetadataEndpoints();
            await app.StartAsync();
            try
            {
                const string path="/api/admin/broker-accounts";
                var create=new{provider="BINANCE",environment="PAPER",displayName="Alpha",referenceCurrency="BRL"};
                using var adminA=Client(app); using var adminB=Client(app);
                using (var denied=await adminA.GetAsync(path)) Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
                using (var denied=await adminA.PostAsJsonAsync(path,create)) Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
                foreach(var role in new[]{"operator","reviewer"})
                {
                    using var unauthorized=Client(app);
                    await Login(unauthorized,role,password);
                    using(var denied=await unauthorized.GetAsync(path)) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                    using(var denied=await unauthorized.PostAsJsonAsync(path,create)) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                    using(var denied=await unauthorized.GetAsync(path+"/"+testnetId+"/BINANCE/TESTNET/public-feed-status")) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                }
                await Login(adminA,"owner-a",password);
                await Login(adminB,"owner-b",password);
                using(var catalog=await adminA.GetAsync(path+"/providers"))
                {
                    Assert.Equal(HttpStatusCode.OK,catalog.StatusCode);
                    Assert.True(catalog.Headers.CacheControl!.NoStore);
                    using var data=JsonDocument.Parse(await catalog.Content.ReadAsStringAsync());
                    var provider=Assert.Single(data.RootElement.GetProperty("providers").EnumerateArray());
                    Assert.Equal("BINANCE",provider.GetProperty("provider").GetString());
                    Assert.Equal("PAPER",provider.GetProperty("environment").GetString());
                    Assert.False(provider.GetProperty("tradingAuthorized").GetBoolean());
                }
                adminA.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using(var denied=await adminA.PostAsJsonAsync(path,create)) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                adminA.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,new[]{"1","1"});
                using(var denied=await adminA.PostAsJsonAsync(path,create)) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                adminA.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                adminA.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                using(var bad=await adminA.PostAsJsonAsync(path,new{create.provider,create.environment,create.displayName,create.referenceCurrency,ownerId=ownerB}))
                    Assert.Equal(HttpStatusCode.BadRequest,bad.StatusCode);
                using(var bad=await adminA.PostAsJsonAsync(path,new{create.provider,create.environment,create.displayName,create.referenceCurrency,apiKey="synthetic-marker"}))
                    Assert.Equal(HttpStatusCode.BadRequest,bad.StatusCode);
                using(var bad=await adminA.PostAsJsonAsync(path,new{create.provider,environment="REAL",create.displayName,create.referenceCurrency}))
                    Assert.Equal(HttpStatusCode.BadRequest,bad.StatusCode);
                Guid account; string version;
                using(var created=await adminA.PostAsJsonAsync(path,create))
                {
                    Assert.Equal(HttpStatusCode.Created,created.StatusCode);
                    Assert.True(created.Headers.CacheControl!.NoStore);
                    using var data=JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                    account=data.RootElement.GetProperty("accountId").GetGuid();
                    version=data.RootElement.GetProperty("version").GetString()!;
                    Assert.Equal("DISABLED",data.RootElement.GetProperty("state").GetString());
                    Assert.False(data.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    Assert.False(data.RootElement.TryGetProperty("ownerId",out _));
                }
                var exact=path+"/"+account+"/BINANCE/PAPER";
                using(var own=await adminA.GetAsync(exact))
                {
                    Assert.Equal(HttpStatusCode.OK,own.StatusCode);
                    Assert.True(own.Headers.CacheControl!.NoStore);
                }
                var diagnostic=exact+"/public-feed-status";
                using(var own=await adminA.GetAsync(diagnostic))
                {
                    Assert.Equal(HttpStatusCode.OK,own.StatusCode);
                    using var json=JsonDocument.Parse(await own.Content.ReadAsStringAsync());
                    Assert.Equal("NOT_ENABLED",json.RootElement.GetProperty("status").GetString());
                    Assert.False(json.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var crossed=await adminB.GetAsync(diagnostic)) Assert.Equal(HttpStatusCode.NotFound,crossed.StatusCode);
                using(var anonymous=Client(app))
                using(var denied=await anonymous.GetAsync(diagnostic)) Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);

                using(var bad=await adminA.GetAsync(diagnostic+"?ownerId="+ownerB)) Assert.Equal(HttpStatusCode.BadRequest,bad.StatusCode);
                using(var crossed=await adminA.GetAsync(path+"/"+account+"/BINANCE/REAL/public-feed-status"))
                    Assert.Equal(HttpStatusCode.NotFound,crossed.StatusCode);
                var update=new{displayName="Renamed",referenceCurrency="USDT",state="PAPER_PUBLIC_READ_ENABLED",version};
                foreach(var method in new[]{HttpMethod.Delete,HttpMethod.Patch,HttpMethod.Post})
                {
                    using var unsupported=new HttpRequestMessage(method,exact)
                    { Content=JsonContent.Create(update) };
                    using var blocked=await adminA.SendAsync(unsupported);
                    Assert.Contains(blocked.StatusCode,new[]{HttpStatusCode.MethodNotAllowed,HttpStatusCode.Forbidden});
                }
                using(var crossed=await adminB.GetAsync(exact)) Assert.Equal(HttpStatusCode.NotFound,crossed.StatusCode);
                using(var crossed=await adminB.PutAsJsonAsync(exact,update)) Assert.Equal(HttpStatusCode.NotFound,crossed.StatusCode);
                using(var crossed=await adminA.PutAsJsonAsync(path+"/"+account+"/BINANCE/REAL",update))
                    Assert.Equal(HttpStatusCode.NotFound,crossed.StatusCode);
                using(var invalid=await adminA.PutAsJsonAsync(exact,new{update.displayName,update.referenceCurrency,state="REAL_ENABLED",version}))
                    Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
                var legacy=await db.BrokerAccountMetadata.AsNoTracking().SingleAsync(x=>x.AccountId==testnetId);
                using(var invalid=await adminA.PutAsJsonAsync(path+"/"+testnetId+"/BINANCE/TESTNET",
                    new{update.displayName,update.referenceCurrency,update.state,version=Convert.ToBase64String(legacy.Version)}))
                    Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
                using(var edited=await adminA.PutAsJsonAsync(exact,update))
                {
                    Assert.Equal(HttpStatusCode.OK,edited.StatusCode);
                    Assert.True(edited.Headers.CacheControl!.NoStore);
                    using var data=JsonDocument.Parse(await edited.Content.ReadAsStringAsync());
                    Assert.Equal("PAPER_PUBLIC_READ_ENABLED",data.RootElement.GetProperty("state").GetString());
                    Assert.NotEqual(version,data.RootElement.GetProperty("version").GetString());
                    Assert.False(data.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var read=await adminA.GetAsync(diagnostic))
                {
                    Assert.Equal(HttpStatusCode.OK,read.StatusCode);
                    Assert.True(read.Headers.CacheControl!.NoStore);
                    using var json=JsonDocument.Parse(await read.Content.ReadAsStringAsync());
                    Assert.Equal("NO_CACHED_DATA",json.RootElement.GetProperty("status").GetString());
                }
                var observed=DateTimeOffset.UtcNow.AddSeconds(-5);
                db.MarketQuotes.AddRange(RacMarketSymbols.Supported.Select(symbol=>new MarketQuote
                    { Symbol=symbol, PriceUsdt=17.123m, Source=RacMarketSymbols.Source, ObservedUtc=observed }));
                await db.SaveChangesAsync();
                using(var read=await adminA.GetAsync(diagnostic))
                {
                    Assert.Equal(HttpStatusCode.OK,read.StatusCode);
                    Assert.True(read.Headers.CacheControl!.NoStore);
                    var body=await read.Content.ReadAsStringAsync();
                    using var json=JsonDocument.Parse(body);
                    Assert.Equal("COLLECTOR_UNCONFIRMED",json.RootElement.GetProperty("status").GetString());
                    Assert.Equal(12,json.RootElement.GetProperty("quoteCount").GetInt32());
                    Assert.Equal(account,json.RootElement.GetProperty("accountId").GetGuid());
                    Assert.False(json.RootElement.GetProperty("privateConnectionVerified").GetBoolean());
                    Assert.False(json.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    Assert.DoesNotContain("17.123",body);
                    Assert.DoesNotContain("priceUsdt",body);
                }
                using(var stale=await adminA.PutAsJsonAsync(exact,update))
                {
                    Assert.Equal(HttpStatusCode.Conflict,stale.StatusCode);
                    Assert.True(stale.Headers.CacheControl!.NoStore);
                }
                adminB.DefaultRequestHeaders.Add("X-Owner-Id",ownerA.ToString());
                using(var read=await adminB.GetAsync(path+"?ownerId="+ownerA))
                {
                    Assert.Equal(HttpStatusCode.OK,read.StatusCode);
                    Assert.True(read.Headers.CacheControl!.NoStore);
                    using var data=JsonDocument.Parse(await read.Content.ReadAsStringAsync());
                    Assert.Empty(data.RootElement.GetProperty("accounts").EnumerateArray());
                }
                using(var created=await adminB.PostAsJsonAsync(path+"?ownerId="+ownerA,create))
                    Assert.Equal(HttpStatusCode.Created,created.StatusCode);

                Assert.Equal(3,await db.BrokerAccountMetadata.AsNoTracking().CountAsync());
                Assert.Equal(2,await db.BrokerAccountMetadata.AsNoTracking().CountAsync(x=>x.OwnerId==ownerA));
                Assert.Equal(1,await db.BrokerAccountMetadata.AsNoTracking().CountAsync(x=>x.OwnerId==ownerB));
                Assert.Equal(4,await db.BrokerAccountMetadataEvents.CountAsync());
                await ThroughWebProxy(app,password);
                Assert.Equal(4,await db.BrokerAccountMetadata.AsNoTracking().CountAsync());
                Assert.Equal(3,await db.BrokerAccountMetadata.AsNoTracking().CountAsync(x=>x.OwnerId==ownerA));
                Assert.Equal(6,await db.BrokerAccountMetadataEvents.CountAsync());
                Assert.Equal(0,await db.TestnetOrders.CountAsync());
                Assert.Equal(0,handler.Calls);
            }
            finally{await app.StopAsync();}
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }

    // Real built RAC.Web process; its only backend is the explicit loopback
    // API fixture above (whose DbContext uses disposable LocalDB).
    private static async Task ThroughWebProxy(WebApplication api,string password)
    {
        var webRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "..","..","..","..","..","src","RAC.Web"));
        var configuration=new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var dll=Path.Combine(webRoot,"bin",configuration,"net10.0","RAC.Web.dll");
        Assert.True(File.Exists(dll),"Expected RAC.Web build output.");
        var reserve=new TcpListener(IPAddress.Loopback,0);
        reserve.Start();var port=((IPEndPoint)reserve.LocalEndpoint).Port;reserve.Stop();
        var url="http://127.0.0.1:"+port;
        var info=new ProcessStartInfo("dotnet")
        {
            WorkingDirectory=webRoot,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        info.ArgumentList.Add(dll);info.ArgumentList.Add("--urls");info.ArgumentList.Add(url);
        info.Environment["RacApi__BaseUrl"]=api.Urls.Single();
        info.Environment["ASPNETCORE_URLS"]=url;
        info.Environment["ASPNETCORE_ENVIRONMENT"]="Development";
        info.Environment.Remove("RAC_SQLSERVER_CONNECTION_FILE");
        info.Environment.Remove("RAC_SQLSERVER_CONNECTION");
        using var web=Process.Start(info)??throw new InvalidOperationException("Cannot start loopback Web fixture.");
        web.BeginOutputReadLine();web.BeginErrorReadLine();
        try
        {
            using var client=new HttpClient(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false})
                {BaseAddress=new Uri(url)};
            var ready=false;
            for(var i=0;i<120&&!web.HasExited;i++)
            {
                try
                {
                    using var page=await client.GetAsync("/broker-admin.html");
                    if(page.IsSuccessStatusCode){ready=true;break;}
                }
                catch(HttpRequestException){}
                await Task.Delay(150);
            }
            Assert.True(ready,"Metadata UI not served by loopback Web fixture.");
            const string path="/api/admin/broker-accounts";
            using(var denied=await client.GetAsync(path)) Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            await Login(client,"operator",password);
            using(var denied=await client.GetAsync(path)) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
            await Login(client,"owner-a",password);
            using(var denied=await client.GetAsync(path+"?ownerId=spoof")) Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);
            Guid account;string version;
            using(var created=await client.PostAsJsonAsync(path,new
            {provider="BINANCE",environment="PAPER",displayName="Proxy fixture",referenceCurrency="BRL"}))
            {
                Assert.Equal(HttpStatusCode.Created,created.StatusCode);
                Assert.True(created.Headers.CacheControl!.NoStore);
                using var json=JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                account=json.RootElement.GetProperty("accountId").GetGuid();
                version=json.RootElement.GetProperty("version").GetString()!;
            }
            var route=path+"/"+account+"/BINANCE/PAPER";
            var update=new{displayName="Proxy edited",referenceCurrency="BRL",state="PAPER_PUBLIC_READ_ENABLED",version};
            client.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
            using(var denied=await client.PutAsJsonAsync(route,update)) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            using(var denied=await client.PutAsJsonAsync("/api/admin/agents",update)) Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);
            using(var edited=await client.PutAsJsonAsync(route,update))
            {
                Assert.Equal(HttpStatusCode.OK,edited.StatusCode);
                Assert.True(edited.Headers.CacheControl!.NoStore);
                using var json=JsonDocument.Parse(await edited.Content.ReadAsStringAsync());
                Assert.False(json.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            }
            var diagnostic=route+"/public-feed-status";
            using(var read=await client.GetAsync(diagnostic))
            {
                Assert.Equal(HttpStatusCode.OK,read.StatusCode);
                Assert.True(read.Headers.CacheControl!.NoStore);
                using var json=JsonDocument.Parse(await read.Content.ReadAsStringAsync());
                Assert.Equal("COLLECTOR_UNCONFIRMED",json.RootElement.GetProperty("status").GetString());
                Assert.False(json.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            }
            using(var queried=await client.GetAsync(diagnostic+"?override=true")) Assert.Equal(HttpStatusCode.NotFound,queried.StatusCode);
            using(var denied=await client.PostAsJsonAsync(diagnostic,new{})) Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);
            using(var denied=await client.PutAsJsonAsync(diagnostic,update)) Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);

            using(var stale=await client.PutAsJsonAsync(route,update)) Assert.Equal(HttpStatusCode.Conflict,stale.StatusCode);
        }
        finally
        {
            if(!web.HasExited) web.Kill(entireProcessTree:true);
            await web.WaitForExitAsync();
        }
    }

    private static HttpClient Client(WebApplication app)
    {
        var client=new HttpClient(new HttpClientHandler{UseCookies=true}){BaseAddress=new Uri(app.Urls.Single())};
        client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
        return client;
    }

    private static async Task Login(HttpClient client,string userName,string password)
    {
        using var response=await client.PostAsJsonAsync("/api/auth/login",new{userName,password});
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
    }

    private sealed class NoProviderCalls:HttpMessageHandler
    {
        public int Calls{get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            throw new InvalidOperationException("Metadata API must never contact a provider.");
        }
    }
}
