using System.Net;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Tests;

public sealed partial class RacAnaLocalChecklistHttpTests
{
    private const string SecondModel="qwen2.5:1b";
    private static readonly string SecondDigest=new('b',64);

    private static Dictionary<string,string?> MultiSettings()
    {
        var settings=new Dictionary<string,string?>
        {
            [Prefix+"Model"]=null,[Prefix+"ModelDigest"]=null
        };
        void Entry(int index,string name,string digest,string quality,string latency,string capacity)
        {
            var p=Prefix+$"Models:{index}:";
            settings[p+"Name"]=name;
            settings[p+"Digest"]=digest;
            settings[p+"Task"]="ANA_CHECKLIST";
            settings[p+"QualityBasisPoints"]=quality;
            settings[p+"LatencyMilliseconds"]=latency;
            settings[p+"ContextTokens"]="1024";
            settings[p+"CapacitySlots"]=capacity;
        }
        Entry(0,Model,Digest,"7000","1000","1");
        Entry(1,SecondModel,SecondDigest,"9000","5000","1");
        return settings;
    }

    [Fact]
    public async Task ConfiguredMultiModelChecklistRoutesOnePinnedCandidateAndReadinessMatchesSelected()
    {
        await using var fake=await ModelFixture.StartAsync();
        fake.HasSecondModel=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:MultiSettings());
        using var owner=api.Client(RacRoles.Administrator);
        using(var ready=await owner.GetAsync(ReadinessPath))
        {
            Assert.Equal(HttpStatusCode.OK,ready.StatusCode);
            using var body=JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
            Assert.Equal(SecondModel,body.RootElement.GetProperty("model").GetString());
            Assert.False(body.RootElement.GetProperty("inferenceVerified").GetBoolean());
            Assert.False(body.RootElement.GetProperty("licenseVerified").GetBoolean());
        }
        using(var result=await Post(owner,GoodBody))
        {
            Assert.Equal(HttpStatusCode.OK,result.StatusCode);
            using var body=JsonDocument.Parse(await result.Content.ReadAsStringAsync());
            Assert.Equal("LOCAL_REVIEW_CHECKLIST",body.RootElement.GetProperty("status").GetString());
            Assert.Equal(SecondModel,body.RootElement.GetProperty("receipt").GetProperty("modelTag").GetString());
            Assert.False(body.RootElement.GetProperty("executionAuthorized").GetBoolean());
            Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            Assert.Equal(0,body.RootElement.GetProperty("externalTokens").GetInt32());
        }
        Assert.Equal(SecondModel,fake.LastGeneratedModel);
        Assert.Equal(3,fake.RequestCount);
        Assert.Equal(1,fake.GenerateCount);
        Assert.Equal(0,api.Database.Calls);
    }

    [Fact]
    public async Task SelectedModelUnavailableNeverFallsBackToAnAvailableLowerRankedModel()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:MultiSettings());
        using var owner=api.Client(RacRoles.Administrator);
        using var response=await Post(owner,GoodBody);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
        Assert.Equal(1,fake.RequestCount);
        Assert.Equal(0,fake.GenerateCount);
    }

    [Theory]
    [InlineData("latency")]
    [InlineData("capacity")]
    [InlineData("context")]
    [InlineData("ordinal-tie")]
    public async Task DeclaredEligibilityAndDeterministicRankingSelectExpectedPin(string variant)
    {
        var s=MultiSettings();
        var expected=Model;
        switch(variant)
        {
            case "latency":s[Prefix+"Models:1:LatencyMilliseconds"]="10001";break;
            case "capacity":s[Prefix+"Models:1:CapacitySlots"]="0";break;
            case "context":s[Prefix+"Models:1:ContextTokens"]="512";break;
            case "ordinal-tie":
                s[Prefix+"Models:1:QualityBasisPoints"]="7000";
                s[Prefix+"Models:1:LatencyMilliseconds"]="1000";
                expected=SecondModel;break;
        }
        await using var fake=await ModelFixture.StartAsync();
        fake.HasSecondModel=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:s);
        using var owner=api.Client(RacRoles.Administrator);
        using var response=await owner.GetAsync(ReadinessPath);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expected,body.RootElement.GetProperty("model").GetString());
        Assert.Equal(1,fake.RequestCount);
        Assert.Equal(0,fake.GenerateCount);
    }

    [Theory]
    [InlineData("mixed")]
    [InlineData("cloud")]
    [InlineData("digest")]
    [InlineData("alias")]
    [InlineData("unknown")]
    [InlineData("gap")]
    [InlineData("quantity")]
    [InlineData("task")]
    [InlineData("no-eligible")]
    [InlineData("nested")]
    public async Task InvalidRegistryOrNoEligibleCandidateFailsClosedBeforeSockets(string variant)
    {
        var s=MultiSettings();
        switch(variant)
        {
            case "mixed":s[Prefix+"Model"]=Model;break;
            case "cloud":s[Prefix+"Models:1:Name"]="model:cloud";break;
            case "digest":s[Prefix+"Models:1:Digest"]="unapproved";break;
            case "alias":s[Prefix+"Models:1:Name"]=Model.ToUpperInvariant();break;
            case "unknown":s[Prefix+"Models:1:Endpoint"]="http://127.0.0.1:2";break;
            case "gap":
                foreach(var pair in s.Where(p=>p.Key.StartsWith(Prefix+"Models:1:",StringComparison.Ordinal)).ToArray())
                {s.Remove(pair.Key);s[pair.Key.Replace("Models:1:","Models:2:")]=pair.Value;}
                break;
            case "quantity":s[Prefix+"Models:1:CapacitySlots"]="2";break;
            case "task":s[Prefix+"Models:1:Task"]="UNKNOWN";break;
            case "no-eligible":
                s[Prefix+"Models:0:CapacitySlots"]="0";s[Prefix+"Models:1:CapacitySlots"]="0";break;
            case "nested":s[Prefix+"Models:1:Name:Child"]="forbidden";break;
        }
        await using var fake=await ModelFixture.StartAsync();
        fake.HasSecondModel=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:s);
        using var owner=api.Client(RacRoles.Administrator);
        using(var response=await owner.GetAsync(ReadinessPath))Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
        using(var response=await Post(owner,GoodBody))Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
        Assert.Equal(0,fake.RequestCount);
        Assert.Equal(0,api.Database.Calls);
    }

    [Fact]
    public async Task MultiModelRevocationDuringProbeSuppressesResultAndFutureSockets()
    {
        await using var fake=await ModelFixture.StartAsync();
        fake.HasSecondModel=true;fake.HoldTags=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:MultiSettings());
        using var owner=api.Client(RacRoles.Administrator);
        var pending=owner.GetAsync(ReadinessPath);
        try
        {
            await fake.TagReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            api.Configuration[Prefix+"Models:0:QualityBasisPoints"]="8000";
            fake.ReleaseTags.TrySetResult();
            using(var result=await pending)Assert.Equal(HttpStatusCode.ServiceUnavailable,result.StatusCode);
            using(var result=await Post(owner,GoodBody))Assert.Equal(HttpStatusCode.ServiceUnavailable,result.StatusCode);
            Assert.Equal(1,fake.RequestCount);
            Assert.Equal(0,fake.GenerateCount);
        }
        finally{fake.ReleaseTags.TrySetResult();}
    }

    [Fact]
    public async Task MultiModelRevocationDuringGenerationSuppressesReceipt()
    {
        await using var fake=await ModelFixture.StartAsync();
        fake.HasSecondModel=true;fake.HoldTags=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true",settings:MultiSettings());
        using var owner=api.Client(RacRoles.Administrator);
        var pending=Post(owner,GoodBody);
        try
        {
            await fake.TagReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            api.Configuration[Prefix+"Models:1:CapacitySlots"]="0";
            fake.ReleaseTags.TrySetResult();
            using(var result=await pending)
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable,result.StatusCode);
                Assert.DoesNotContain("receipt",await result.Content.ReadAsStringAsync());
            }
            var count=fake.RequestCount;
            using(var later=await Post(owner,GoodBody))Assert.Equal(HttpStatusCode.ServiceUnavailable,later.StatusCode);
            Assert.Equal(count,fake.RequestCount);
            Assert.Equal(0,api.Database.Calls);
        }
        finally{fake.ReleaseTags.TrySetResult();}
    }
}