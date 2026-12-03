using RAC.Application;
namespace RAC.Tests;
public sealed class RacScientificReviewChecklistTests
{
    [Fact]
    public void CompleteDocumentationNeverGrantsScientificOrTradingApproval()
    {
        var result=RacScientificReviewChecklist.Inspect(new("hypothesis","method","dataset","results","limitations","replication","applicability"));
        Assert.Equal("DOCUMENTED_UNVERIFIED",result.Status);
        Assert.Empty(result.MissingCriteria);
        Assert.False(result.ScientificValidated);
        Assert.False(result.SharingAuthorized);
        Assert.False(result.TradingAuthorized);
    }
    [Theory]
    [InlineData("HYPOTHESIS")]
    [InlineData("METHODOLOGY")]
    [InlineData("DATASET_REFERENCE")]
    [InlineData("RESULTS")]
    [InlineData("LIMITATIONS")]
    [InlineData("INDEPENDENT_REPLICATION_REFERENCE")]
    [InlineData("RAC_APPLICABILITY")]
    public void EachCriterionIsCheckedIndependently(string missingCriterion)
    {
        var complete=new RacScientificReviewChecklist.Assessment("h","m","d","r","l","i","a");
        var incomplete=missingCriterion switch
        {
            "HYPOTHESIS"=>complete with {Hypothesis=null},
            "METHODOLOGY"=>complete with {Methodology=null},
            "DATASET_REFERENCE"=>complete with {DatasetReference=null},
            "RESULTS"=>complete with {Results=null},
            "LIMITATIONS"=>complete with {Limitations=null},
            "INDEPENDENT_REPLICATION_REFERENCE"=>complete with {IndependentReplicationReference=null},
            "RAC_APPLICABILITY"=>complete with {RacApplicability=null},
            _=>throw new ArgumentOutOfRangeException(nameof(missingCriterion))
        };
        var result=RacScientificReviewChecklist.Inspect(incomplete);
        Assert.Equal("INCOMPLETE",result.Status);
        Assert.Equal(new[]{missingCriterion},result.MissingCriteria);
        Assert.False(result.ScientificValidated);
        Assert.False(result.SharingAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("too-long")]
    [InlineData("control")]
    public void InvalidFieldContentNeverCountsAsDocumented(string invalidKind)
    {
        var invalid=invalidKind switch
        {
            ""=>"",
            " "=>" ",
            "too-long"=>new string('x',4001),
            "control"=>"\0",
            _=>throw new ArgumentOutOfRangeException(nameof(invalidKind))
        };
        var result=RacScientificReviewChecklist.Inspect(new(invalid,"m","d","r","l","i","a"));
        Assert.Equal("INCOMPLETE",result.Status);
        Assert.Equal(new[]{"HYPOTHESIS"},result.MissingCriteria);
        Assert.False(result.ScientificValidated);
        Assert.False(result.SharingAuthorized);
        Assert.False(result.TradingAuthorized);
    }
    [Fact]
    public void MissingOrInvalidFieldsAreReported()
    {
        var result=RacScientificReviewChecklist.Inspect(new(null," ",new string('x',4001),"\0",null,null,null));
        Assert.Equal("INCOMPLETE",result.Status);
        Assert.Equal(7,result.MissingCriteria.Length);
        Assert.False(result.ScientificValidated);
        Assert.False(result.SharingAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}
