using Review = RAC.Application.RacSyntheticCrisisIntervalSummary;

namespace RAC.Tests;

public sealed class RacSyntheticOrganizationalCrisisExampleTests
{
    [Fact]
    public void Fictional_review_conflict_and_service_unavailability_overlap_without_operational_action()
    {
        var r=Review.Summarize([new("DEMO-REVIEW-CONFLICT",0,30,30),
            new("DEMO-SERVICE-UNAVAILABLE",10,50,25),new("DEMO-RECOVERY-RECORD",50,60,10)]);
        Assert.Equal("SYNTHETIC_ONLY",r.Scope);
        Assert.Equal(60,r.AnyUnavailableSeconds);
        Assert.Equal(20,r.ConcurrentEventSeconds);
        Assert.Equal(2,r.MaximumConcurrentEvents);
        Assert.Equal(1,r.DeclaredTargetExceedances);
    }
}
