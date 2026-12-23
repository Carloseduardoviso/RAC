using System.Net;
using System.Text.Json;
using RAC.Api.Security;
using RAC.Domain;

namespace RAC.Tests;

public sealed partial class RacAnaLocalChecklistHttpTests
{
    private const string RegistryPath="/api/ana/local-checklist/registry";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegistryViewOwnerSeesOnlyDeclaredMetadataWithoutSockets(bool legacy)
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:legacy?null:MultiSettings());
        using var owner=api.Client(RacRoles.Administrator);
        using var response=await owner.GetAsync(RegistryPath);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var raw=await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Digest,raw);
        Assert.DoesNotContain(SecondDigest,raw);
        Assert.DoesNotContain(fake.Endpoint,raw);
        using var doc=JsonDocument.Parse(raw);
        var root=doc.RootElement;
        Assert.Equal(legacy?"LEGACY_PIN":"OPERATOR_DECLARED",root.GetProperty("source").GetString());
        Assert.Equal(legacy?Model:SecondModel,root.GetProperty("selectedModel").GetString());
        Assert.Equal(0,root.GetProperty("externalTokens").GetInt32());
        foreach(var flag in new[]{"measurementsVerified","licenseVerified","serverAttested","executionAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        var entries=root.GetProperty("models").EnumerateArray().ToArray();
        Assert.Equal(legacy?1:2,entries.Length);
        var selected=Assert.Single(entries,x=>x.GetProperty("selected").GetBoolean());
        Assert.Equal(legacy?Model:SecondModel,selected.GetProperty("model").GetString());
        Assert.Equal("ANA_CHECKLIST",selected.GetProperty("task").GetString());
        Assert.True(selected.GetProperty("eligible").GetBoolean());
        if(legacy)
        {
            foreach(var field in new[]{"qualityBasisPoints","latencyMilliseconds","contextTokens","capacitySlots"})
                Assert.Equal(JsonValueKind.Null,selected.GetProperty(field).ValueKind);
        }
        else
        {
            Assert.Equal(9000,selected.GetProperty("qualityBasisPoints").GetInt32());
            Assert.Equal(5000,selected.GetProperty("latencyMilliseconds").GetInt32());
            Assert.Equal(1024,selected.GetProperty("contextTokens").GetInt32());
            Assert.Equal(1,selected.GetProperty("capacitySlots").GetInt32());
        }
        Assert.Equal(0,fake.RequestCount);
        Assert.Equal(0,api.Database.Calls);
    }

    [Fact]
    public async Task RegistryViewIneligibleCandidateIsRetainedAsDeclaredNotSelected()
    {
        var settings=MultiSettings();
        settings[Prefix+"Models:1:CapacitySlots"]="0";
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:settings);
        using var owner=api.Client(RacRoles.Administrator);
        using var response=await owner.GetAsync(RegistryPath);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root=doc.RootElement;
        Assert.Equal(Model,root.GetProperty("selectedModel").GetString());
        var blocked=Assert.Single(root.GetProperty("models").EnumerateArray(),x=>x.GetProperty("model").GetString()==SecondModel);
        Assert.False(blocked.GetProperty("eligible").GetBoolean());
        Assert.False(blocked.GetProperty("selected").GetBoolean());
        Assert.Equal(0,fake.RequestCount);
    }

    [Fact]
    public async Task RegistryViewRejectsUnauthorizedCsrfBodyQueryAndConfigurationChange()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:MultiSettings());
        using var anonymous=api.Client(null);
        using(var denied=await anonymous.GetAsync(RegistryPath))Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
        using var other=api.Client(RacRoles.Operator);
        using(var denied=await other.GetAsync(RegistryPath))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
        using var owner=api.Client(RacRoles.Administrator);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        using(var denied=await owner.GetAsync(RegistryPath))Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
        owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
        using(var denied=await owner.GetAsync(RegistryPath+"?model=override:1"))Assert.Equal(HttpStatusCode.BadRequest,denied.StatusCode);
        using(var request=new HttpRequestMessage(HttpMethod.Get,RegistryPath){Content=new StringContent("override")})
        using(var denied=await owner.SendAsync(request))Assert.Equal(HttpStatusCode.BadRequest,denied.StatusCode);
        api.Configuration[Prefix+"Models:0:QualityBasisPoints"]="8000";
        using(var denied=await owner.GetAsync(RegistryPath))Assert.Equal(HttpStatusCode.ServiceUnavailable,denied.StatusCode);
        Assert.Equal(0,fake.RequestCount);
        Assert.Equal(0,api.Database.Calls);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("invalid-endpoint")]
    [InlineData("invalid-registry")]
    [InlineData("no-eligible")]
    public async Task RegistryViewUnavailableNeverDisclosesPrivateConfiguration(string variant)
    {
        var settings=MultiSettings();
        if(variant=="invalid-registry")settings[Prefix+"Models:1:Digest"]="PRIVATE_BAD_DIGEST";
        if(variant=="no-eligible")
        {
            settings[Prefix+"Models:0:CapacitySlots"]="0";
            settings[Prefix+"Models:1:CapacitySlots"]="0";
        }
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(variant=="invalid-endpoint"?"http://localhost:11434":fake.Endpoint,
            variant=="disabled"?null:"true",settings:settings);
        using var owner=api.Client(RacRoles.Administrator);
        using var denied=await owner.GetAsync(RegistryPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,denied.StatusCode);
        Assert.True(denied.Headers.CacheControl!.NoStore);
        var raw=await denied.Content.ReadAsStringAsync();
        Assert.DoesNotContain("PRIVATE_BAD_DIGEST",raw);
        Assert.DoesNotContain("localhost:11434",raw);
        Assert.DoesNotContain(SecondModel,raw);
        Assert.Equal(0,fake.RequestCount);
    }
}
