using RAC.Application;
namespace RAC.Tests;
public sealed class RacIndependentReviewerScreeningTests
{
    private static readonly string Hash=new('A',64);
    private static readonly string[] Internal=["ana","rebeca","carlos"];
    private static RacIndependentReviewerScreening.Declaration Valid()=>new("external-reviewer",Hash,"University","replication-reference",false,false,false);
    [Fact]
    public void CompleteDeclarationNeverEstablishesIndependenceOrAuthorization()
    {
        var r=RacIndependentReviewerScreening.Inspect(Valid(),Hash,Internal);
        Assert.Equal("DECLARED_UNVERIFIED",r.State);
        Assert.False(r.IndependenceVerified);
        Assert.False(r.ScientificValidated);
        Assert.False(r.SharingAuthorized);
        Assert.False(r.TradingAuthorized);
    }
    [Theory]
    [InlineData(" ANA ")]
    [InlineData("Rebeca")]
    [InlineData("carlos")]
    public void InternalReviewerIsBlocked(string id)
    {
        var r=RacIndependentReviewerScreening.Inspect(Valid() with {ReviewerId=id},Hash,Internal);
        Assert.Contains("REVIEWER_NOT_INDEPENDENT",r.Reasons);
    }
    [Fact]
    public void StaleSourceAndUnknownOrDeclaredConflictsAreBlocked()
    {
        var r=RacIndependentReviewerScreening.Inspect(Valid() with {SourceSha256=new string('B',64),FinancialConflict=true,SupervisoryConflict=null,ReplicationReference=""},Hash,Internal);
        Assert.Equal("SCREENING_BLOCKED",r.State);
        Assert.Contains("SOURCE_NOT_BOUND",r.Reasons);
        Assert.Contains("CONFLICT_OR_UNDECLARED",r.Reasons);
        Assert.Contains("DOCUMENTATION_MISSING",r.Reasons);
    }
}
