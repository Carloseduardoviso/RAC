using RAC.Application;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryReviewTests
{
    [Theory]
    [InlineData(true,true,true,true)]
    [InlineData(false,true,true,false)]
    [InlineData(true,false,true,false)]
    [InlineData(true,true,false,false)]
    public void RequiresAllThreeLeaders(bool ana,bool rebeca,bool carlos,bool eligible)
    {
        var id=Guid.NewGuid();
        var result=RacCollectiveMemoryReview.Evaluate(id,[
            new(id,"ana","a",ana),new(id,"rebeca","b",rebeca),new(id,"carlos","c",carlos)]);
        Assert.Equal(eligible,result.EligibleForResearchSharing);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void RejectsMissingConflictingOrUnrelatedEvidence()
    {
        var id=Guid.NewGuid();
        var review=new RacCollectiveMemoryReview.Review(id,"ana","a",true);
        Assert.Equal("PENDING_REVIEW",RacCollectiveMemoryReview.Evaluate(id,[review]).State);
        Assert.Equal("INVALID_REVIEW",RacCollectiveMemoryReview.Evaluate(id,[review,review]).State);
        Assert.Equal("INVALID_REVIEW",RacCollectiveMemoryReview.Evaluate(id,[review with {MemoryId=Guid.NewGuid()}]).State);
        Assert.Equal("INVALID_REVIEW",RacCollectiveMemoryReview.Evaluate(id,[review with {ReviewerId="gabriel"}]).State);
        Assert.Equal("INVALID_REVIEW",RacCollectiveMemoryReview.Evaluate(id,[review with {EvidenceId=""}]).State);
        Assert.Throws<ArgumentException>(()=>RacCollectiveMemoryReview.Evaluate(Guid.Empty,[]));
    }
}
