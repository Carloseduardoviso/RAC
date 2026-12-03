using RAC.Application;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacScientificEvidenceVerifierTests
{
    [Theory]
    [InlineData(true,"DOCUMENTED_UNVERIFIED")]
    [InlineData(false,"SOURCE_NOT_BOUND")]
    public void SourceBindingNeverProvesSubmittedCriteria(bool bound,string expected)
    {
        var checklist=RacScientificReviewChecklist.Inspect(new("h","m","d","r","l","i","a"));
        var result=RacScientificEvidenceVerifier.Describe(checklist,bound);
        Assert.Equal(expected,result.State);
        Assert.Equal(8,result.Criteria.Length);
        Assert.All(result.Criteria.Skip(1),c=>Assert.Equal("DOCUMENTED_UNVERIFIED",c.Status));
        Assert.False(result.ScientificValidated);
        Assert.False(result.SharingAuthorized);
        Assert.False(result.TradingAuthorized);
    }
    [Fact]
    public void MissingCriteriaRemainIncompleteEvenWithBoundSource()
    {
        var checklist=RacScientificReviewChecklist.Inspect(new(null,"m","d","r","l","i","a"));
        var result=RacScientificEvidenceVerifier.Describe(checklist,true);
        Assert.Equal("INCOMPLETE",result.State);
        Assert.Contains(result.Criteria,c=>c.Name=="HYPOTHESIS" && c.Status=="INCOMPLETE");
    }
}
