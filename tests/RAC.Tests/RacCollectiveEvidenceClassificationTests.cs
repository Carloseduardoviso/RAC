using RAC.Application;

namespace RAC.Tests;

public sealed class RacCollectiveEvidenceClassificationTests
{
    [Fact]
    public void AllObservationCombinationsRemainNonAuthorizing()
    {
        for(var mask=0;mask<32;mask++)
        {
            bool Has(int bit)=>(mask & (1<<bit))!=0;
            var result=RacCollectiveEvidenceClassification.Describe(
                new(Has(0),Has(1),Has(2),Has(3),Has(4)));
            Assert.Equal(Has(0)?"SOURCE_EXISTS":"SOURCE_MISSING",result.SourceStatus);
            Assert.Equal(Has(0)&&Has(1)?"REPORTED_VERIFIED":"NOT_ESTABLISHED",result.IntegrityStatus);
            Assert.Equal(Has(0)&&Has(1)&&Has(2)?"REPORTED_REPRODUCED":"NOT_ESTABLISHED",result.ReplayStatus);
            Assert.Equal(Has(0)&&Has(3)?"REPORTED_VALIDATED":"NOT_ESTABLISHED",result.ScientificStatus);
            Assert.Equal(Has(0)&&Has(4)?"REPORTED_AUTHENTICATED":"NOT_ESTABLISHED",result.ReviewStatus);
            Assert.False(result.SharingAuthorized);
            Assert.False(result.TradingAuthorized);
        }
    }

    [Fact]
    public void NullObservationIsRejected()
        => Assert.Throws<ArgumentNullException>(()=>RacCollectiveEvidenceClassification.Describe(null!));
}
