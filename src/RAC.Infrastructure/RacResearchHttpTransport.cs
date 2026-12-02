namespace RAC.Infrastructure;

// Dedicated anonymous transport for explicit public research diagnostics.
internal static class RacResearchHttpTransport
{
    internal static HttpClientHandler CreateHandler()=>new()
    {
        AllowAutoRedirect=false,
        UseCookies=false,
        UseDefaultCredentials=false,
        Credentials=null
    };

    internal static HttpClient CreateClient()
    {
        var http=new HttpClient(CreateHandler()) { Timeout=TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RAC-Research/1.0");
        return http;
    }
}
