using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

// Synthetic cookie tickets and a deterministic read-only reader. This suite never
// connects to SQL, starts a worker, opens Ollama, or creates a real session.
public sealed class RacLocalChecklistQueueDiagnosticHttpTests
{
    private const string Path="/api/admin/local-checklist-queue/status";
    private const string Flag="Specialists:AnaAdvisory:LocalChecklist:QueueDiagnostic:Enabled";
    private static readonly string[] Keys=["capacity","dispatchAuthorized","executionAuthorized","expiredRunning",
        "observedUtc","pending","remaining","running","scope","tradingAuthorized"];
    private const string Sentinel="PRIVATE_DIAGNOSTIC_FAILURE";
    private static readonly Guid OwnerId=Guid.Parse("12345678-abcd-4321-9876-1234567890ab");
    private static readonly Guid SessionId=Guid.Parse("22345678-abcd-4321-9876-1234567890ab");

    private sealed class Reader:IRacLocalChecklistQueueDiagnostic
    {
        public int Calls;
        public ClaimsPrincipal? Principal;
        public Func<bool>? Permit;
        public Action? BeforeReturn;
        public Exception? Error;
        public RacLocalChecklistQueueDiagnosticSnapshot Value=new(2,3,1,DateTimeOffset.UtcNow.AddSeconds(-1));
        public Task<RacLocalChecklistQueueDiagnosticSnapshot> ReadAsync(ClaimsPrincipal principal,Func<bool> stillPermitted,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Calls++;Principal=principal;Permit=stillPermitted;
            if(Error is not null)throw Error;
            BeforeReturn?.Invoke();
            return Task.FromResult(Value);
        }
    }

    private sealed class Fixture:IAsyncDisposable
    {
        public required WebApplication App{get;init;}
        public required Reader Reader{get;init;}
        public required HttpClient Client{get;init;}
        public static async Task<Fixture> Start(string? enabled="true",bool registerReader=true)
        {
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration[Flag]=enabled;
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);
            // Only routing is exercised here; production reader must independently
            // revalidate user/session/password and gate inside its read transaction.
            builder.Services.PostConfigure<CookieAuthenticationOptions>(RacAuthentication.Scheme,
                options=>options.Events.OnValidatePrincipal=_=>Task.CompletedTask);
            builder.Services.AddRacLocalChecklistQueueDiagnostic(builder.Configuration);
            var reader=new Reader();
            builder.Services.RemoveAll<IRacLocalChecklistQueueDiagnostic>();
            if(registerReader)builder.Services.AddSingleton<IRacLocalChecklistQueueDiagnostic>(reader);
            var app=builder.Build();
            app.UseRacSecurity();app.MapRacLocalChecklistQueueDiagnostic();
            try
            {
                await app.StartAsync();
                return new(){App=app,Reader=reader,Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
                    {BaseAddress=new Uri(app.Urls.Single())}};
            }
            catch{await app.DisposeAsync();throw;}
        }
        private string Cookie(string role,bool session,bool duplicate=false)
        {
            var claims=new List<Claim>{new(ClaimTypes.Name,"fixture-owner"),new(ClaimTypes.NameIdentifier,OwnerId.ToString("D")),
                new(ClaimTypes.Role,role)};
            if(session)
            {
                claims.Add(new("rac:session-id",SessionId.ToString("D")));
                claims.Add(new("rac:password-version",Convert.ToBase64String(new byte[32])));
                if(duplicate)claims.Add(new("rac:session-id",SessionId.ToString("D")));
            }
            var identity=new ClaimsIdentity(claims,RacAuthentication.Scheme);
            var ticket=new AuthenticationTicket(new ClaimsPrincipal(identity),
                new AuthenticationProperties{ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},RacAuthentication.Scheme);
            var options=App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(RacAuthentication.Scheme);
            return "RAC.Session="+options.TicketDataFormat.Protect(ticket);
        }
        public async Task<JsonElement> Call(HttpStatusCode expected,string target=Path,string? role=RacRoles.Administrator,
            bool session=true,bool duplicate=false,bool csrf=true,HttpMethod? method=null,string? body=null,bool boundary=true)
        {
            using var request=new HttpRequestMessage(method??HttpMethod.Get,new Uri(Client.BaseAddress!.GetLeftPart(UriPartial.Authority)+target,
                new UriCreationOptions{DangerousDisablePathAndQueryCanonicalization=true}));
            if(role is not null)request.Headers.Add("Cookie",Cookie(role,session,duplicate));
            if(csrf)request.Headers.Add(RacAuthentication.CsrfHeader,"1");
            if(body is not null)request.Content=new StringContent(body,Encoding.UTF8,"application/json");
            using var response=await Client.SendAsync(request);
            Assert.Equal(expected,response.StatusCode);
            if(boundary)Assert.True(response.Headers.CacheControl?.NoStore);
            var raw=await response.Content.ReadAsStringAsync();
            foreach(var hidden in new[]{Sentinel,"digest","sha256","prompt","leaseId","password","fixture-owner",OwnerId.ToString("D"),SessionId.ToString("D")})
                Assert.DoesNotContain(hidden,raw,StringComparison.OrdinalIgnoreCase);
            if(expected!=HttpStatusCode.OK){if(boundary)Assert.True(string.IsNullOrWhiteSpace(raw));return default;}
            using var json=JsonDocument.Parse(raw);return json.RootElement.Clone();
        }
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();try{await App.StopAsync();}finally{await App.DisposeAsync();}
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("1")]
    [InlineData("invalid")]
    public async Task Absent_or_invalid_flag_never_calls_diagnostic_reader(string? enabled)
    {
        await using var f=await Fixture.Start(enabled);
        await f.Call(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0,f.Reader.Calls);
        f.App.Configuration[Flag]="true";
        await f.Call(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0,f.Reader.Calls);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task No_reader_registered_remains_unavailable_even_when_flag_true(string enabled)
    {
        await using var f=await Fixture.Start(enabled,registerReader:false);
        Assert.Null(f.App.Services.GetService<IRacLocalChecklistQueueDiagnostic>());
        await f.Call(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0,f.Reader.Calls);
    }

    [Fact]
    public async Task Exact_session_claims_and_csrf_required_before_reader()
    {
        await using var f=await Fixture.Start();
        await f.Call(HttpStatusCode.Unauthorized,role:null);
        await f.Call(HttpStatusCode.Forbidden,role:RacRoles.Operator);
        await f.Call(HttpStatusCode.Forbidden,role:RacRoles.RiskReviewer);
        await f.Call(HttpStatusCode.Unauthorized,session:false);
        await f.Call(HttpStatusCode.Unauthorized,duplicate:true);
        await f.Call(HttpStatusCode.Forbidden,csrf:false);
        Assert.Equal(0,f.Reader.Calls);
    }

    [Fact]
    public async Task Literal_get_complete_safe_counts_no_write_or_generic_query()
    {
        await using var f=await Fixture.Start();
        foreach(var target in new[]{Path+"?",Path+"?ownerId=private",Path+"?limit=100",Path+"/",Path.Replace("/api","/API")})
            await f.Call(HttpStatusCode.BadRequest,target);
        await f.Call(HttpStatusCode.BadRequest,body:"{}");
        await f.Call(HttpStatusCode.Forbidden,method:HttpMethod.Post,boundary:false);
        Assert.Equal(0,f.Reader.Calls);
        var result=await f.Call(HttpStatusCode.OK);
        Assert.Equal(Keys,result.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal));
        Assert.Equal("GLOBAL_ACTIVE_METADATA",result.GetProperty("scope").GetString());
        Assert.Equal(2,result.GetProperty("pending").GetInt32());
        Assert.Equal(3,result.GetProperty("running").GetInt32());
        Assert.Equal(1,result.GetProperty("expiredRunning").GetInt32());
        Assert.Equal(100,result.GetProperty("capacity").GetInt32());
        Assert.Equal(95,result.GetProperty("remaining").GetInt32());
        foreach(var name in new[]{"dispatchAuthorized","executionAuthorized","tradingAuthorized"})
            Assert.False(result.GetProperty(name).GetBoolean());
        Assert.Equal(1,f.Reader.Calls);
        Assert.Equal(OwnerId.ToString("D"),f.Reader.Principal!.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        Assert.True(f.Reader.Permit!());
    }

    [Theory]
    [InlineData(-1,0,0)]
    [InlineData(100,1,0)]
    [InlineData(0,1,2)]
    [InlineData(1,0,-1)]
    [InlineData(int.MaxValue,int.MaxValue,0)]
    public async Task Impossible_counts_fail_closed(int pending,int running,int expired)
    {
        await using var f=await Fixture.Start();
        f.Reader.Value=new(pending,running,expired,DateTimeOffset.UtcNow.AddSeconds(-1));
        await f.Call(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Invalid_clock_and_reader_failure_never_expose_details()
    {
        await using var f=await Fixture.Start();
        f.Reader.Value=new(0,0,0,DateTimeOffset.UtcNow.AddMinutes(1));
        await f.Call(HttpStatusCode.ServiceUnavailable);
        f.Reader.Value=new(0,0,0,DateTimeOffset.UtcNow.AddMinutes(-2));
        await f.Call(HttpStatusCode.ServiceUnavailable);
        f.Reader.Error=new InvalidOperationException(Sentinel);
        await f.Call(HttpStatusCode.ServiceUnavailable);
        f.Reader.Error=new UnauthorizedAccessException(Sentinel);
        await f.Call(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Revocation_while_reading_suppresses_snapshot_and_cannot_reenable()
    {
        await using var f=await Fixture.Start();
        f.Reader.BeforeReturn=()=>f.App.Configuration[Flag]="false";
        await f.Call(HttpStatusCode.ServiceUnavailable);
        Assert.False(f.Reader.Permit!());
        f.App.Configuration[Flag]="true";
        await f.Call(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(1,f.Reader.Calls);
    }
}
