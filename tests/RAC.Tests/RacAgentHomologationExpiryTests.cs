using RAC.Domain;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacAgentHomologationExpiryTests
{
    [Theory]
    [InlineData("REGISTERED","HOMOLOGATION_START:2026-12-19T12:00:00.0000000Z")]
    [InlineData("ACTIVE","HOMOLOGATION_STOP")]
    [InlineData("ACTIVE","HOMOLOGATION_START:invalid")]
    [InlineData("PENDING_HOMOLOGATION","HOMOLOGATION_START:2026-12-19T12:00:00.0000000Z")]
    public void InvalidLifecycleCannotProvideLease(string state,string reason)
    {
        Assert.Null(RacAgentHomologationStore.ParseExpiry(new RacOrganizationLifecycle
        { MemberId="ana",State=state,Reason=reason }));
    }
    [Fact]
    public void ValidLifecyclePreservesRecordedExpiry()
    {
        var expiry=new DateTimeOffset(2026,12,19,12,0,0,TimeSpan.Zero);
        Assert.Equal(expiry,RacAgentHomologationStore.ParseExpiry(new RacOrganizationLifecycle
        { MemberId="ana",State="ACTIVE",Reason="HOMOLOGATION_START:"+expiry.UtcDateTime.ToString("O") }));
    }
}
