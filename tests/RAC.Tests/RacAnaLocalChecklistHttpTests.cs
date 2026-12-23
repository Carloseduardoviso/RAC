using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RAC.Api;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed partial class RacAnaLocalChecklistHttpTests
{
    private const string Path = "/api/ana/local-checklist/rehearsal";
    private const string Prefix = "Specialists:AnaAdvisory:LocalChecklist:";
    private const string Model = "qwen2.5:3b";
    private static readonly string Digest = new('a', 64);
    private static readonly Guid FixtureOwner = new("11111111-2222-3333-4444-555555555555");
    private const string GoodBody = "{\"mode\":\"SYNTHETIC_PAPER\",\"scenario\":\"COMPLETE_DECLARED\"}";

    [Fact]
    public async Task DefaultClosedAndPostStartupEnableCannotContactFixture()
    {
        await using var fake = await ModelFixture.StartAsync();
        await using var api = await ApiFixture.StartAsync(fake.Endpoint, enabled: null);
        using var owner = api.Client(RacRoles.Administrator);
        using (var disabled = await Post(owner, GoodBody))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
            Assert.True(disabled.Headers.CacheControl!.NoStore);
        }
        api.Configuration[Prefix + "Enabled"] = "true";
        using (var stillDisabled = await Post(owner, GoodBody))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, stillDisabled.StatusCode);
        Assert.Equal(0, fake.RequestCount);
        Assert.Equal(0, api.Database.Calls);
        Assert.DoesNotContain(api.App.Services.GetServices<IHostedService>(), x => x is RacAnaAdvisoryWorker);
    }

    [Theory]
    [InlineData("invalid-endpoint")]
    [InlineData("invalid-pin")]
    [InlineData("invalid-enabled")]
    public async Task InvalidConfigurationFailsClosedNeverEchoesValuesOrContactModel(string kind)
    {
        await using var fake = await ModelFixture.StartAsync();
        await using var api = await ApiFixture.StartAsync(kind == "invalid-endpoint" ? "http://localhost:11434" : fake.Endpoint,
            enabled: kind == "invalid-enabled" ? "yes" : "true",
            digest: kind == "invalid-pin" ? "not-a-digest" : Digest);
        using var owner = api.Client(RacRoles.Administrator);
        using var response = await Post(owner, GoodBody);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("not-a-digest", body);
        Assert.DoesNotContain("localhost:11434", body);
        Assert.Equal(0, fake.RequestCount);
        Assert.Equal(0, api.Database.Calls);
    }

    [Fact]
    public async Task OwnerPolicyExactClaimsCsrfAndStrictBodyBlockEveryUnauthorizedSocket()
    {
        await using var fake = await ModelFixture.StartAsync();
        await using var api = await ApiFixture.StartAsync(fake.Endpoint, enabled: "true");
        using var anonymous = api.Client(null);
        using (var denied = await Post(anonymous, GoodBody)) Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        foreach (var role in new[] { RacRoles.Operator, RacRoles.RiskReviewer })
        {
            using var other = api.Client(role);
            using var denied = await Post(other, GoodBody);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using (var badOwner = api.Client(RacRoles.Administrator, "not-a-guid"))
        using (var denied = await Post(badOwner, GoodBody))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var owner = api.Client(RacRoles.Administrator);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        using (var denied = await Post(owner, GoodBody)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, new[] { "1", "1" });
        using (var denied = await Post(owner, GoodBody)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");

        foreach (var invalid in new[]
        {
            "{\"mode\":\"REAL\",\"scenario\":\"COMPLETE_DECLARED\"}",
            "{\"mode\":\"SYNTHETIC_PAPER\",\"scenario\":\"UNKNOWN\"}",
            "{\"mode\":\"SYNTHETIC_PAPER\"}",
            "{\"mode\":\"SYNTHETIC_PAPER\",\"scenario\":\"COMPLETE_DECLARED\",\"scenario\":\"RISK_NOTICE\"}",
            "{\"Mode\":\"SYNTHETIC_PAPER\",\"scenario\":\"COMPLETE_DECLARED\"}",
            GoodBody[..^1] + ",\"prompt\":\"synthetic forbidden override\"}",
            GoodBody[..^1] + ",\"model\":\"external:1\"}",
            GoodBody[..^1] + ",\"ownerId\":\"spoof\"}",
            "null"
        })
        {
            using var denied = await Post(owner, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        }

        using (var denied = await Post(owner, GoodBody, Path + "?prompt=override"))
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        using (var denied = await owner.PostAsync(Path, new StringContent(GoodBody, Encoding.UTF8, "text/plain")))
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, denied.StatusCode);
        using (var denied = await Post(owner, new string('x', 257)))
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, denied.StatusCode);
        using (var chunked = new OversizeChunkedContent())
        using (var denied = await owner.PostAsync(Path, chunked))
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, denied.StatusCode);
        using (var denied = await owner.GetAsync(Path))
            Assert.Contains(denied.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.Forbidden });

        Assert.Equal(0, fake.RequestCount);
        Assert.Equal(0, api.Database.Calls);
    }

    [Fact]
    public async Task EnabledOwnerFixtureUsesRealAdapterAndNoDbThenRiskAndRevocationNeverCallModel()
    {
        await using var fake = await ModelFixture.StartAsync();
        await using var api = await ApiFixture.StartAsync(fake.Endpoint, enabled: "true");
        Assert.DoesNotContain(api.App.Services.GetServices<IHostedService>(), x => x is RacAnaAdvisoryWorker);
        using var owner = api.Client(RacRoles.Administrator);
        using (var response = await Post(owner, GoodBody))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl!.NoStore);
            var raw = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            Assert.Equal("SYNTHETIC_PAPER", root.GetProperty("mode").GetString());
            Assert.Equal("COMPLETE_DECLARED", root.GetProperty("scenario").GetString());
            Assert.Equal("LOCAL_REVIEW_CHECKLIST", root.GetProperty("status").GetString());
            Assert.Equal("HUMAN_REVIEW_REQUIRED", root.GetProperty("deterministicStatus").GetString());
            Assert.Equal("VERIFY_SOURCE_INTEGRITY", root.GetProperty("reviewFocus")[0].GetString());
            Assert.Equal(JsonValueKind.Object, root.GetProperty("receipt").ValueKind);
            Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
            Assert.False(root.GetProperty("executionAuthorized").GetBoolean());
            Assert.False(root.GetProperty("promptActivationAuthorized").GetBoolean());
            Assert.False(root.GetProperty("semanticTruthVerified").GetBoolean());
            Assert.False(root.GetProperty("independentReviewVerified").GetBoolean());
            Assert.Equal(0, root.GetProperty("externalTokens").GetInt32());
            Assert.DoesNotContain(FixtureOwner.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(fake.Endpoint, raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Suggest only a checklist", raw);
        }
        Assert.Equal(2, fake.RequestCount);

        foreach (var (scenario, status, deterministic) in new[]
        {
            ("RISK_NOTICE", "DETERMINISTIC_BLOCKED", "RISK_REVIEW_REQUIRED"),
            ("MALFORMED_REPORT", "MALFORMED_CURRENT_EVIDENCE", "INCOMPLETE_REVIEW"),
            ("INCOMPLETE", "DETERMINISTIC_BLOCKED", "INCOMPLETE_REVIEW")
        })
        {
            using var response = await Post(owner, GoodBody.Replace("COMPLETE_DECLARED", scenario));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(status, doc.RootElement.GetProperty("status").GetString());
            Assert.Equal(deterministic, doc.RootElement.GetProperty("deterministicStatus").GetString());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("receipt").ValueKind);
            Assert.Equal(0, doc.RootElement.GetProperty("reviewFocus").GetArrayLength());
        }
        Assert.Equal(2, fake.RequestCount);

        api.Configuration[Prefix + "Enabled"] = "false";
        using (var denied = await Post(owner, GoodBody)) Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
        api.Configuration[Prefix + "Enabled"] = "true";
        api.Configuration[Prefix + "ModelDigest"] = new string('b', 64);
        using (var denied = await Post(owner, GoodBody)) Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
        Assert.Equal(2, fake.RequestCount);
        Assert.Equal(0, api.Database.Calls);
    }

    [Fact]
    public async Task MissingPinAtEndpointAndMalformedModelReplyAreNotSuccessfulChecklist()
    {
        await using var fake = await ModelFixture.StartAsync();
        await using var api = await ApiFixture.StartAsync(fake.Endpoint, enabled: "true");
        using var owner = api.Client(RacRoles.Administrator);
        fake.HasModel = false;
        using (var denied = await Post(owner, GoodBody))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
            using var json = JsonDocument.Parse(await denied.Content.ReadAsStringAsync());
            Assert.Equal("LOCAL_INFERENCE_UNAVAILABLE", json.RootElement.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("receipt").ValueKind);
        }
        Assert.Equal(1, fake.RequestCount);
        fake.HasModel = true;
        fake.ReplyWithUnsafeField = true;
        using (var denied = await Post(owner, GoodBody))
        {
            Assert.Equal(HttpStatusCode.BadGateway, denied.StatusCode);
            var raw = await denied.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(raw);
            Assert.Equal("LOCAL_RESPONSE_REJECTED", json.RootElement.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("receipt").ValueKind);
            Assert.DoesNotContain("execute", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("rejectionReason", raw, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(3, fake.RequestCount);
        Assert.Equal(0, api.Database.Calls);
    }

    private const string ReadinessPath="/api/ana/local-checklist/readiness";

    [Fact]
    public async Task ReadinessOwnerChecksDeclaredModelWithoutInferenceAndNoSql()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,enabled:"true");
        using var owner=api.Client(RacRoles.Administrator);
        using var response=await owner.GetAsync(ReadinessPath);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var raw=await response.Content.ReadAsStringAsync();
        using var json=JsonDocument.Parse(raw);
        var root=json.RootElement;
        Assert.Equal("MODEL_REPORTED_MATCH",root.GetProperty("status").GetString());
        Assert.Equal(Model,root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("modelReportedMatch").GetBoolean());
        foreach(var field in new[]{"inferenceVerified","licenseVerified","serverAttested","executionAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(field).GetBoolean());
        Assert.Equal(0,root.GetProperty("externalTokens").GetInt32());
        Assert.DoesNotContain(Digest,raw);Assert.DoesNotContain(fake.Endpoint,raw);
        Assert.DoesNotContain(FixtureOwner.ToString(),raw,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1,fake.RequestCount);Assert.Equal(0,fake.GenerateCount);Assert.Equal(0,api.Database.Calls);
        fake.HasModel=false;
        using var unavailable=await owner.GetAsync(ReadinessPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,unavailable.StatusCode);
        Assert.Equal(2,fake.RequestCount);Assert.Equal(0,fake.GenerateCount);
    }

    [Fact]
    public async Task ReadinessRejectsUnauthorizedCsrfQueryBodyAndRevokedConfigurationWithoutSocket()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,enabled:"true");
        using var anonymous=api.Client(null);
        using(var denied=await anonymous.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
        using var other=api.Client(RacRoles.Operator);
        using(var denied=await other.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
        using var badOwner=api.Client(RacRoles.Administrator,"not-guid");
        using(var denied=await badOwner.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
        using var owner=api.Client(RacRoles.Administrator);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        using(var denied=await owner.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
        owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,new[]{"1","1"});
        using(var denied=await owner.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
        using(var denied=await owner.GetAsync(ReadinessPath+"?model=other:1"))Assert.Equal(HttpStatusCode.BadRequest,denied.StatusCode);
        using(var request=new HttpRequestMessage(HttpMethod.Get,ReadinessPath){Content=new StringContent("not authorized")})
        using(var denied=await owner.SendAsync(request))Assert.Equal(HttpStatusCode.BadRequest,denied.StatusCode);
        api.Configuration[Prefix+"Enabled"]="false";
        using(var denied=await owner.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.ServiceUnavailable,denied.StatusCode);
        api.Configuration[Prefix+"Enabled"]="true";api.Configuration[Prefix+"ModelDigest"]=new string('b',64);
        using(var denied=await owner.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.ServiceUnavailable,denied.StatusCode);
        Assert.Equal(0,fake.RequestCount);Assert.Equal(0,api.Database.Calls);
    }

    [Fact]
    public async Task ReadinessDefaultOffAndInvalidConfigurationNeverContactFixture()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using(var api=await ApiFixture.StartAsync(fake.Endpoint,enabled:null))
        using(var owner=api.Client(RacRoles.Administrator))
        {
            using var response=await owner.GetAsync(ReadinessPath);
            Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
            Assert.True(response.Headers.CacheControl!.NoStore);
            api.Configuration[Prefix+"Enabled"]="true";
            using var stillDisabled=await owner.GetAsync(ReadinessPath);
            Assert.Equal(HttpStatusCode.ServiceUnavailable,stillDisabled.StatusCode);
        }
        await using(var api=await ApiFixture.StartAsync(fake.Endpoint,enabled:"true",digest:"invalid"))
        using(var owner=api.Client(RacRoles.Administrator))
        using(var response=await owner.GetAsync(ReadinessPath))
            Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
        Assert.Equal(0,fake.RequestCount);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("digest")]
    [InlineData("reload")]
    public async Task ReadinessDoesNotReportPositiveAfterConfigurationRevocationDuringProbe(string change)
    {
        await using var fake=await ModelFixture.StartAsync();
        fake.HoldTags=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,enabled:"true");
        using var owner=api.Client(RacRoles.Administrator);
        var pending=owner.GetAsync(ReadinessPath);
        try
        {
            await fake.TagReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if(change=="disabled")api.Configuration[Prefix+"Enabled"]="false";
            else if(change=="digest")api.Configuration[Prefix+"ModelDigest"]=new string('b',64);
            else ((IConfigurationRoot)api.Configuration).Reload();
            fake.ReleaseTags.TrySetResult();
            using var response=await pending;
            Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(json.RootElement.GetProperty("modelReportedMatch").GetBoolean());
            Assert.Equal(JsonValueKind.Null,json.RootElement.GetProperty("model").ValueKind);
            Assert.Equal(1,fake.RequestCount);Assert.Equal(0,fake.GenerateCount);
        }
        finally{fake.ReleaseTags.TrySetResult();}
    }

    private static Task<HttpResponseMessage> Post(HttpClient http, string body, string path = Path) =>
        http.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));

    private sealed class ApiFixture(WebApplication app, NeverDbFactory database, SessionFixture session) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public NeverDbFactory Database { get; } = database;
        public SessionFixture Session { get; } = session;
        public IConfiguration Configuration => App.Configuration;

        public static async Task<ApiFixture> StartAsync(string endpoint, string? enabled, string? digest = null, IReadOnlyDictionary<string,string?>? settings = null)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration.Sources.Clear();
            var values = new Dictionary<string, string?>
            {
                [Prefix + "Enabled"] = enabled, [Prefix + "Endpoint"] = endpoint,
                [Prefix + "Model"] = Model, [Prefix + "ModelDigest"] = digest ?? Digest
            };
            if(settings is not null) foreach(var pair in settings) values[pair.Key]=pair.Value;
            builder.Configuration.AddInMemoryCollection(values);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            var database = new NeverDbFactory();
            builder.Services.AddSingleton<IDbContextFactory<RacDbContext>>(database);
            builder.Services.AddRacAuthentication(true);
            // Synthetic ticket only, no real sessions or persisted users. Keep production
            // policy, scheme, role checks, routing and CSRF middleware unchanged.
            builder.Services.PostConfigure<CookieAuthenticationOptions>(RacAuthentication.Scheme,
                options => options.Events.OnValidatePrincipal = _ => Task.CompletedTask);
            builder.Services.AddRacAnaAdvisory(builder.Configuration);
            var session = new SessionFixture();
            Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.RemoveAll<IRacAnaChecklistSessionVerifier>(builder.Services);
            builder.Services.AddSingleton<IRacAnaChecklistSessionVerifier>(session);
            var app = builder.Build();
            app.UseRacSecurity();
            app.MapRacAnaAdvisories();
            await app.StartAsync();
            return new(app, database, session);
        }

        public HttpClient Client(string? role, string? id = null, Action<List<Claim>>? editClaims = null)
        {
            var client = new HttpClient { BaseAddress = new Uri(App.Urls.Single()) };
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
            if (role is not null)
            {
                var options = App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                    .Get(RacAuthentication.Scheme);
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, id ?? FixtureOwner.ToString("D")),
                    new(ClaimTypes.Role, role), new(ClaimTypes.Name, FixtureName),
                    new("rac:session-id", FixtureSession.ToString("D")),
                    new("rac:password-version", FixturePasswordVersion)
                };
                editClaims?.Invoke(claims);
                var identity = new ClaimsIdentity(claims, RacAuthentication.Scheme);
                var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), RacAuthentication.Scheme);
                client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie",
                    options.Cookie.Name + "=" + options.TicketDataFormat.Protect(ticket));
            }
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    private sealed class NeverDbFactory : IDbContextFactory<RacDbContext>
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public RacDbContext CreateDbContext()
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("Synthetic endpoint must not access SQL.");
        }
    }

    private sealed class ModelFixture(WebApplication app) : IAsyncDisposable
    {
        private int requests;
        private int generates;
        public int GenerateCount => Volatile.Read(ref generates);
        public int RequestCount => Volatile.Read(ref requests);
        public bool HasModel { get; set; } = true;
        public bool HasSecondModel { get; set; }
        public string? LastGeneratedModel { get; private set; }
        public bool HoldTags { get; set; }
        public bool HoldGenerate { get; set; }
        public TaskCompletionSource GenerateReceived { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseGenerate { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource TagReceived { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseTags { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool ReplyWithUnsafeField { get; set; }
        public string Endpoint => app.Urls.Single();

        public static async Task<ModelFixture> StartAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>());
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var fixture = new ModelFixture(app);
            app.MapGet("/api/tags", async (CancellationToken ct) =>
            {
                Interlocked.Increment(ref fixture.requests);
                fixture.TagReceived.TrySetResult();
                if(fixture.HoldTags)await fixture.ReleaseTags.Task.WaitAsync(ct);
                var tags = new List<object>();
                if(fixture.HasModel)tags.Add(new {name=Model,digest=Digest});
                if(fixture.HasSecondModel)tags.Add(new {name=SecondModel,digest=SecondDigest});
                return Results.Json(new {models=tags});
            });
            app.MapPost("/api/generate", async (HttpRequest request) =>
            {
                Interlocked.Increment(ref fixture.requests);
                Interlocked.Increment(ref fixture.generates);
                fixture.GenerateReceived.TrySetResult();
                if(fixture.HoldGenerate)await fixture.ReleaseGenerate.Task.WaitAsync(request.HttpContext.RequestAborted);
                using var doc = await JsonDocument.ParseAsync(request.Body);
                var prompt = doc.RootElement.GetProperty("prompt").GetString()!;
                fixture.LastGeneratedModel=doc.RootElement.GetProperty("model").GetString();
                var hash = Regex.Match(prompt, @"advisory_sha256=([A-F0-9]{64})").Groups[1].Value;
                var response = fixture.ReplyWithUnsafeField
                    ? "{\"advisory_sha256\":\"" + hash + "\",\"focus\":[\"VERIFY_SOURCE_INTEGRITY\"],\"execute\":true}"
                    : JsonSerializer.Serialize(new { advisory_sha256 = hash, focus = new[]{ "VERIFY_SOURCE_INTEGRITY" } });
                return Results.Json(new { model = fixture.LastGeneratedModel, response, done = true, prompt_eval_count = 40, eval_count = 12 });
            });
            await app.StartAsync();
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class OversizeChunkedContent : HttpContent
    {
        public OversizeChunkedContent() => Headers.ContentType = new("application/json");
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(new byte[257], 0, 257);
    }
}
