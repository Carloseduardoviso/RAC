using RAC.Application;
namespace RAC.Tests;
public sealed class RacScientificReviewConsensusTests
{
    [Fact]
    public void ThreeCurrentReviewsNeverAuthorizeSharing()
    {
        var rows=new[]{"ana","rebeca","carlos"}.Select(id=>new RacScientificReviewConsensus.Review(id,"current","DOCUMENTED_UNVERIFIED")).ToArray();
        var result=RacScientificReviewConsensus.Inspect("current",rows);
        Assert.Equal("DOCUMENTED_CONSENSUS_UNVERIFIED",result.State);
        Assert.False(result.ScientificValidated);
        Assert.False(result.SharingAuthorized);
        Assert.False(result.TradingAuthorized);
    }
    [Fact]
    public void StaleIncompleteAndDuplicateReviewsCannotEstablishConsensus()
    {
        RacScientificReviewConsensus.Review[] rows=[new("ana","old","DOCUMENTED_UNVERIFIED"),new("rebeca","current","INCOMPLETE"),new("carlos","current","DOCUMENTED_UNVERIFIED")];
        var result=RacScientificReviewConsensus.Inspect("current",rows);
        Assert.Equal("PENDING_REVIEWERS",result.State);
        Assert.Equal(new[]{"ana"},result.MissingReviewers);
        Assert.Equal(new[]{"rebeca"},result.IncompleteReviewers);
        Assert.Equal("AMBIGUOUS",RacScientificReviewConsensus.Inspect("current",rows.Append(rows[1])).State);
    }
}
