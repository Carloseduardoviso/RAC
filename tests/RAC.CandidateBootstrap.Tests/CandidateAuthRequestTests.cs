using System.Text.Json;
using RAC.CandidateBootstrap;

namespace RAC.CandidateBootstrap.Tests;

public sealed class CandidateAuthRequestTests
{
    private static readonly CandidateScope Scope = CandidateScope.Parse("c84514ddf8aa4965ab733d2f8051ff1d");
    private static readonly string Password = "RAC-Candidate!" + new string('a', 48);

    [Fact]
    public async Task Logout_matches_web_json_content_contract_without_sending_password()
    {
        using var request = CandidateAuthRequest.Create(Scope, "logout", Password, true, "RAC.Session=fictitious");
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://" + Scope.WebAlias + ":8080/api/auth/logout", request.RequestUri!.AbsoluteUri);
        Assert.NotNull(request.Content);
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        var body = await request.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Object, json.RootElement.ValueKind);
        Assert.Empty(json.RootElement.EnumerateObject());
        Assert.DoesNotContain(Password, body);
        Assert.Equal("1", Assert.Single(request.Headers.GetValues("X-RAC-CSRF")));
        Assert.Equal("RAC.Session=fictitious", Assert.Single(request.Headers.GetValues("Cookie")));
    }

    [Fact]
    public async Task Missing_csrf_login_is_still_json_and_does_not_forward_a_cookie()
    {
        using var request = CandidateAuthRequest.Create(Scope, "login", Password, false, null);
        Assert.False(request.Headers.Contains("X-RAC-CSRF"));
        Assert.False(request.Headers.Contains("Cookie"));
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
        Assert.Equal(Scope.OwnerName, json.RootElement.GetProperty("userName").GetString());
        Assert.Equal(Password, json.RootElement.GetProperty("password").GetString());
    }
}