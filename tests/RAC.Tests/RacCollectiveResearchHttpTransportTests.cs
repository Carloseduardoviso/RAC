using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveResearchHttpTransportTests
{
    [Fact]
    public void AnonymousResearchTransportDisablesRedirectsCookiesAndCredentials()
    {
        using var handler=RacResearchHttpTransport.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.False(handler.UseDefaultCredentials);
        Assert.Null(handler.Credentials);
        using var client=RacResearchHttpTransport.CreateClient();
        Assert.Equal(TimeSpan.FromSeconds(20),client.Timeout);
        Assert.Null(client.DefaultRequestHeaders.Authorization);
    }
}
