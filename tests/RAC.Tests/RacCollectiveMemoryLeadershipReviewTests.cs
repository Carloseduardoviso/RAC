using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryLeadershipReviewTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnverifiedEvidenceNeverAuthorizesSharing(bool approved)
    {
        var service=new RacCollectiveMemoryLeadershipReview();
        var id=Guid.NewGuid();
        var decisions=await Task.WhenAll(
            service.RecordAnaAsync(id,"unverified",approved,default),
            service.RecordRebecaAsync(id,"unverified",approved,default),
            service.RecordCarlosAsync(id,"unverified",approved,default));
        Assert.All(decisions,d=>{
            Assert.Equal("EVIDENCE_NOT_VERIFIED",d.State);
            Assert.False(d.EligibleForResearchSharing);
            Assert.False(d.TradingAuthorized);
        });
    }
}
