using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveCrossrefLiveTests
{
    [Fact]
    public async Task ExplicitPublicMetadataSmokeCheck()
    {
        if(Environment.GetEnvironmentVariable("RAC_CROSSREF_LIVE_CHECK")!="1") return;
        using var http=RacResearchHttpTransport.CreateClient();
        var result=await new RacCrossrefDoiReader(http).ReadAsync("10.1038/nature14539",default);
        Assert.NotNull(result);
        Assert.Equal("10.1038/nature14539",result.Doi,StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Deep learning",result.Title);
    }
}
