using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using RAC.Api.Security;
using RAC.Domain;

namespace RAC.Tests;

public sealed partial class RacAnaLocalChecklistHttpTests
{
    private const string FixtureName="ana-owner-fixture";
    private static readonly Guid FixtureSession=Guid.Parse("99999999-aaaa-bbbb-cccc-dddddddddddd");
    private static readonly string FixturePasswordVersion=Convert.ToBase64String(new byte[32]);
    private const string SessionSentinel="PRIVATE_SESSION_FAILURE";
    private sealed record SessionState(bool Enabled=true,bool Revoked=false,bool Expired=false,
        string Role=RacRoles.Administrator,string Name=FixtureName,string? PasswordVersion=null,Guid? SessionId=null);

    // A synthetic mutable authorization snapshot; no database/user account is created.
    private sealed class SessionFixture:IRacAnaChecklistSessionVerifier
    {
        private SessionState state=new();
        private int calls;
        public int Calls=>Volatile.Read(ref calls);
        public SessionState State{get=>Volatile.Read(ref state);set=>Volatile.Write(ref state,value);}
        public bool Unavailable;
        public Task<bool> IsCurrentAsync(ClaimsPrincipal principal,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();Interlocked.Increment(ref calls);
            if(Volatile.Read(ref Unavailable))throw new InvalidOperationException(SessionSentinel);
            var s=State;
            return Task.FromResult(s.Enabled&&!s.Revoked&&!s.Expired&&
                principal.FindFirstValue(ClaimTypes.NameIdentifier)==FixtureOwner.ToString("D")&&
                principal.FindFirstValue(ClaimTypes.Role)==s.Role&&s.Role==RacRoles.Administrator&&
                principal.FindFirstValue(ClaimTypes.Name)==s.Name&&
                principal.FindFirstValue("rac:session-id")== (s.SessionId??FixtureSession).ToString("D")&&
                principal.FindFirstValue("rac:password-version")== (s.PasswordVersion??FixturePasswordVersion));
        }
    }

    private static SessionState Changed(string change)=>change switch
    {
        "revoked"=>new(Revoked:true),
        "expired"=>new(Expired:true),
        "disabled"=>new(Enabled:false),
        "role"=>new(Role:RacRoles.Operator),
        "name"=>new(Name:"other-fixture"),
        "password"=>new(PasswordVersion:Convert.ToBase64String(Enumerable.Repeat((byte)1,32).ToArray())),
        "session"=>new(SessionId:Guid.NewGuid()),
        _=>throw new ArgumentOutOfRangeException(nameof(change))
    };

    private static async Task AssertFenced(HttpResponseMessage response,HttpStatusCode expected)
    {
        Assert.Equal(expected,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body=await response.Content.ReadAsStringAsync();
        foreach(var hidden in new[]{FixtureName,FixtureSession.ToString("D"),FixturePasswordVersion,SessionSentinel,
            "LOCAL_REVIEW_CHECKLIST","MODEL_REPORTED_MATCH","VERIFY_SOURCE_INTEGRITY","modelTag","receipt","selectedModel",Model})
            Assert.DoesNotContain(hidden,body,StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("disabled")]
    [InlineData("role")]
    [InlineData("name")]
    [InlineData("password")]
    [InlineData("session")]
    public async Task Readiness_discards_result_if_session_changes_during_fake_tags_request(string change)
    {
        await using var fake=await ModelFixture.StartAsync();fake.HoldTags=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true");
        using var owner=api.Client(RacRoles.Administrator);
        var pending=owner.GetAsync(ReadinessPath);
        try
        {
            await fake.TagReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(api.Session.Calls>=1);
            api.Session.State=Changed(change);
            fake.ReleaseTags.TrySetResult();
            using var response=await pending;
            await AssertFenced(response,HttpStatusCode.Unauthorized);
            Assert.Equal(1,fake.RequestCount);Assert.Equal(0,fake.GenerateCount);
            Assert.True(api.Session.Calls>=2);Assert.Equal(0,api.Database.Calls);
        }
        finally{fake.ReleaseTags.TrySetResult();}
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("password")]
    [InlineData("role")]
    public async Task Rehearsal_discards_receipt_if_session_changes_during_fake_generate(string change)
    {
        await using var fake=await ModelFixture.StartAsync();fake.HoldGenerate=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true");
        using var owner=api.Client(RacRoles.Administrator);
        var pending=Post(owner,GoodBody);
        try
        {
            await fake.GenerateReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(api.Session.Calls>=1);
            api.Session.State=Changed(change);
            fake.ReleaseGenerate.TrySetResult();
            using var response=await pending;
            await AssertFenced(response,HttpStatusCode.Unauthorized);
            Assert.Equal(2,fake.RequestCount);Assert.Equal(1,fake.GenerateCount);
            Assert.True(api.Session.Calls>=2);Assert.Equal(0,api.Database.Calls);
        }
        finally{fake.ReleaseGenerate.TrySetResult();}
    }

    [Theory]
    [InlineData("rac:session-id")]
    [InlineData("rac:password-version")]
    [InlineData(ClaimTypes.Name)]
    [InlineData(ClaimTypes.Role)]
    [InlineData(ClaimTypes.NameIdentifier)]
    public async Task Missing_or_duplicate_exact_identity_claim_is_denied_before_socket(string type)
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true");
        using(var duplicate=api.Client(RacRoles.Administrator,editClaims:claims=>claims.Add(claims.Single(x=>x.Type==type))))
        using(var r=await duplicate.GetAsync(ReadinessPath))await AssertFenced(r,HttpStatusCode.Unauthorized);
        // Removing role fails earlier at policy, which is also appropriate.
        using(var missing=api.Client(RacRoles.Administrator,editClaims:claims=>claims.RemoveAll(x=>x.Type==type)))
        using(var r=await Post(missing,GoodBody))await AssertFenced(r,type==ClaimTypes.Role?HttpStatusCode.Forbidden:HttpStatusCode.Unauthorized);
        Assert.Equal(0,fake.RequestCount);Assert.Equal(0,api.Session.Calls);Assert.Equal(0,api.Database.Calls);
    }

    [Fact]
    public async Task Noncanonical_or_altered_session_claim_is_denied_without_socket()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true");
        foreach(var (type,value) in new[]{("rac:session-id",FixtureSession.ToString("D").ToUpperInvariant()),
            ("rac:session-id",Guid.Empty.ToString("D")),("rac:password-version","invalid"),("rac:password-version",new string('!',44)),
            ("rac:session-id",Guid.NewGuid().ToString("D")),("rac:password-version",Changed("password").PasswordVersion!)})
        {
            using var owner=api.Client(RacRoles.Administrator,editClaims:claims=>{claims.RemoveAll(x=>x.Type==type);claims.Add(new(type,value));});
            using var response=await owner.GetAsync(ReadinessPath);
            await AssertFenced(response,HttpStatusCode.Unauthorized);
        }
        Assert.Equal(0,fake.RequestCount);Assert.Equal(0,api.Database.Calls);
    }

    [Fact]
    public async Task Already_revoked_or_unavailable_session_suppresses_registry_readiness_rehearsal()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true");
        using var owner=api.Client(RacRoles.Administrator);
        api.Session.State=Changed("revoked");
        using(var denied=await owner.GetAsync(RegistryPath))await AssertFenced(denied,HttpStatusCode.Unauthorized);
        using(var denied=await owner.GetAsync(ReadinessPath))await AssertFenced(denied,HttpStatusCode.Unauthorized);
        using(var denied=await Post(owner,GoodBody))await AssertFenced(denied,HttpStatusCode.Unauthorized);
        api.Session.State=new();api.Session.Unavailable=true;
        using(var denied=await owner.GetAsync(RegistryPath))await AssertFenced(denied,HttpStatusCode.ServiceUnavailable);
        using(var denied=await owner.GetAsync(ReadinessPath))await AssertFenced(denied,HttpStatusCode.ServiceUnavailable);
        using(var denied=await Post(owner,GoodBody))await AssertFenced(denied,HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0,fake.RequestCount);Assert.Equal(0,api.Database.Calls);
    }

    [Fact]
    public async Task Session_store_failure_after_fake_tags_does_not_publish_model()
    {
        await using var fake=await ModelFixture.StartAsync();fake.HoldTags=true;
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true");
        using var owner=api.Client(RacRoles.Administrator);
        var pending=owner.GetAsync(ReadinessPath);
        try
        {
            await fake.TagReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            api.Session.Unavailable=true;fake.ReleaseTags.TrySetResult();
            using var response=await pending;await AssertFenced(response,HttpStatusCode.ServiceUnavailable);
            Assert.Equal(1,fake.RequestCount);Assert.Equal(0,fake.GenerateCount);
            Assert.Equal(0,api.Database.Calls);
        }
        finally{fake.ReleaseTags.TrySetResult();}
    }

    [Fact]
    public async Task Every_checklist_route_denial_is_no_store_even_before_endpoint_handler()
    {
        await using var fake=await ModelFixture.StartAsync();
        await using var api=await ApiFixture.StartAsync(fake.Endpoint,"true");
        using var anonymous=api.Client(null);using var op=api.Client(RacRoles.Operator);
        foreach(var (client,status) in new[]{(anonymous,HttpStatusCode.Unauthorized),(op,HttpStatusCode.Forbidden)})
        {
            using(var denied=await client.GetAsync(RegistryPath))await AssertFenced(denied,status);
            using(var denied=await client.GetAsync(ReadinessPath))await AssertFenced(denied,status);
            using(var denied=await Post(client,GoodBody))await AssertFenced(denied,status);
        }
        Assert.Equal(0,fake.RequestCount);Assert.Equal(0,api.Session.Calls);Assert.Equal(0,api.Database.Calls);
    }
}
