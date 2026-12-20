using RAC.Application;
using Xunit;

public sealed class RacOrganizationTransferPolicyTests
{
    [Fact]
    public void RejectsTransferOfFoundingRiskLeader()
    {
        Assert.Throws<ArgumentException>(()=>RacOrganizationTransferPolicy.Propose(RacOrganization.Leaders,"carlos","rebeca"));
    }

    [Fact]
    public void RejectsUnknownSupervisor()
    {
        Assert.Throws<ArgumentException>(()=>RacOrganizationTransferPolicy.Propose(RacOrganization.Leaders,"carlos","unknown"));
    }
}
