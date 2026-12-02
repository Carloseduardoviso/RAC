using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveCrossrefLiveTests
{
    [RacCrossrefLiveFact]
    public async Task ExplicitPublicMetadataSmokeCheck()
    {
        Assert.Equal("1",Environment.GetEnvironmentVariable("RAC_CROSSREF_LIVE_CHECK"));
        using var http=RacResearchHttpTransport.CreateClient();
        var result=await new RacCrossrefDoiReader(http).ReadAsync("10.1038/nature14539",default);
        Assert.NotNull(result);
        Assert.Equal("10.1038/nature14539",result.Doi,StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Deep learning",result.Title);
    }
}
