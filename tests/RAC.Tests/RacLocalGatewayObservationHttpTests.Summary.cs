using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed partial class RacLocalGatewayObservationHttpTests
{
    private const string SummaryPath = "/api/ana/local-gateway/diagnostic-summary";

    [Fact]
    public async Task SummaryReconcilesExistingMeterAndSeparatesMeasuredFromUnknown()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        using var owner = fixture.Client(RacRoles.Administrator);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.FromMilliseconds(2), 5, 1);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.FromMilliseconds(4), 7, 2);
        RacLocalGatewayMetrics.Record(false, "BUSY", TimeSpan.FromMilliseconds(1), null, null);
        RacLocalGatewayMetrics.Record(false, "private-marker", TimeSpan.FromMilliseconds(1), null, null);
        using var response = await owner.GetAsync(SummaryPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal("RAC_LOCAL_GATEWAY_AGGREGATE_V1", root.GetProperty("evidenceKind").GetString());
        Assert.Equal("AGGREGATE_RECONCILED", root.GetProperty("status").GetString());
        Assert.Contains("GATEWAY_FAILURE_OBSERVED", root.GetProperty("reasons").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("PROCESS_AGGREGATE_NOT_PER_CALL", root.GetProperty("uncertainty").GetString());
        Assert.Equal(0, root.GetProperty("declaredExternalTokensBudget").GetInt32());
        var metrics = root.GetProperty("reportedMeterMeasurements");
        Assert.Equal(4, metrics.GetProperty("attempts").GetInt64());
        Assert.Equal(2, metrics.GetProperty("successes").GetInt64());
        Assert.Equal(2, metrics.GetProperty("failures").GetInt64());
        Assert.Equal(2, metrics.GetProperty("meanDurationMilliseconds").GetDouble());
        Assert.Equal(12, metrics.GetProperty("localInputTokens").GetInt64());
        Assert.Equal(3, metrics.GetProperty("localOutputTokens").GetInt64());
        Assert.Equal(4, metrics.GetProperty("externalZeroContractSamples").GetInt64());
        Assert.Equal(3, metrics.GetProperty("rows").GetArrayLength());
        var unknown = root.GetProperty("physicalResourcesAndCosts");
        Assert.Equal("NOT_COLLECTED", unknown.GetProperty("status").GetString());
        foreach (var field in new[] { "cpuPercent", "gpuPercent", "ramPercent", "vramPercent", "storagePercent",
            "queuedTasks", "joules", "monetaryCost", "costPerTask" })
            Assert.Equal(JsonValueKind.Null, unknown.GetProperty(field).ValueKind);
        foreach (var flag in new[] { "sourceAuthenticated", "externalEgressAttested", "semanticTruthVerified",
            "independentReviewVerified", "executionAuthorized", "tradingAuthorized", "activationAuthorized" })
            Assert.False(root.GetProperty(flag).GetBoolean());
        using var metricsResponse = await owner.GetAsync(Path);
        var rendered = await metricsResponse.Content.ReadAsStringAsync();
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rendered))),
            root.GetProperty("aggregateSha256").GetString());
        Assert.DoesNotContain(Owner, body);
        Assert.DoesNotContain("private-marker", body);
        using var second = await owner.GetAsync(SummaryPath);
        Assert.Equal(body, await second.Content.ReadAsStringAsync());
        Assert.Equal(0, fixture.Database.Calls);
    }

    [Fact]
    public async Task SummaryNeverExposesEmptyOrPartialMeterTotals()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        using var owner = fixture.Client(RacRoles.Administrator);
        async Task AssertUnavailable(string status)
        {
            using var response = await owner.GetAsync(SummaryPath);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.True(response.Headers.CacheControl!.NoStore);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            Assert.Equal(status, root.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("reportedMeterMeasurements").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("aggregateSha256").ValueKind);
            Assert.False(root.GetProperty("executionAuthorized").GetBoolean());
        }
        await AssertUnavailable("NO_OBSERVATIONS");
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, null, null);
        await AssertUnavailable("INCOMPLETE_AGGREGATE");
        Assert.Equal(0, fixture.Database.Calls);
    }

    [Fact]
    public async Task SummaryCannotBypassDefaultOffOrReloadRevocation()
    {
        await using (var fixture = await HostFixture.StartAsync(null))
        {
            using var owner = fixture.Client(RacRoles.Administrator);
            using var response = await owner.GetAsync(SummaryPath);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(0, fixture.Database.Calls);
        }
        await using (var fixture = await HostFixture.StartAsync("true"))
        {
            using var owner = fixture.Client(RacRoles.Administrator);
            RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 1, 1);
            using (var before = await owner.GetAsync(SummaryPath))
                Assert.Equal(HttpStatusCode.OK, before.StatusCode);
            ((Microsoft.Extensions.Configuration.IConfigurationRoot)fixture.App.Configuration).Reload();
            using var after = await owner.GetAsync(SummaryPath);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, after.StatusCode);
            Assert.DoesNotContain("aggregateSha256", await after.Content.ReadAsStringAsync());
            Assert.Equal(0, fixture.Database.Calls);
        }
    }

    [Fact]
    public async Task SummaryRequiresOwnerCsrfLiteralBodylessGet()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        using var anonymous = fixture.Client(null);
        using (var response = await anonymous.GetAsync(SummaryPath))
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var other = fixture.Client(RacRoles.Operator);
        using (var response = await other.GetAsync(SummaryPath))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var invalid = fixture.Client(RacRoles.Administrator, duplicateRole: true);
        using (var response = await invalid.GetAsync(SummaryPath))
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var owner = fixture.Client(RacRoles.Administrator);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        using (var response = await owner.GetAsync(SummaryPath))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
        using (var response = await owner.GetAsync(SummaryPath + "?now=true"))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using (var request = new HttpRequestMessage(HttpMethod.Get, SummaryPath)
            { Content = new StringContent("forbidden") })
        using (var response = await owner.SendAsync(request))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using (var response = await owner.PostAsync(SummaryPath, new StringContent("")))
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.Forbidden });
        Assert.Equal(0, fixture.Database.Calls);
    }
}
