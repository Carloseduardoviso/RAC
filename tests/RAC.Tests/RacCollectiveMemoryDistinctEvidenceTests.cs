using RAC.Application;
namespace RAC.Tests;
public sealed class RacCollectiveMemoryDistinctEvidenceTests
{
    [Theory]
    [InlineData("same")]
    [InlineData(" SAME ")]
    public void ReusedEvidenceCannotCompleteReview(string duplicate)
    {
        var id=Guid.NewGuid();
        var result=RacCollectiveMemoryReview.Evaluate(id,[
            new(id,"ana","same",true),new(id,"rebeca",duplicate,true),new(id,"carlos","other",true)]);
        Assert.Equal("INVALID_REVIEW",result.State);
        Assert.False(result.EligibleForResearchSharing);
        Assert.False(result.TradingAuthorized);
    }
}
