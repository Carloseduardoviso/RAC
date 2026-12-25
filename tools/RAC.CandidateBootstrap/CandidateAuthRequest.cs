using System.Net.Http.Json;

namespace RAC.CandidateBootstrap;

// Internal synthetic probe requests must satisfy the Web JSON POST contract.
public static class CandidateAuthRequest
{
    public static HttpRequestMessage Create(CandidateScope scope, string action, string ownerPassword,
        bool csrf, string? cookie)
    {
        if (action is not ("login" or "logout")) throw new InvalidOperationException();
        var request = new HttpRequestMessage(HttpMethod.Post,
            new Uri("http://" + scope.WebAlias + ":8080/api/auth/" + action));
        if (action == "login") request.Content = JsonContent.Create(new { userName = scope.OwnerName, password = ownerPassword });
        else request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        if (csrf) request.Headers.Add("X-RAC-CSRF", "1");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        return request;
    }
}