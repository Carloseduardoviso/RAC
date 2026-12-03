using RAC.Application;
namespace RAC.Tests;
public sealed class RacHumanScientificDecisionTests
{
    private static readonly string Hash=new('A',64);
    private static readonly RacHumanScientificReviewPacket.Packet Packet=new("HUMAN_INSPECTION_REQUIRED",Hash,[],false,false,false);
    private static readonly RacHumanScientificDecision.Request Request=new(Hash,"ACCEPT_FOR_FURTHER_REVIEW","Documented human review");
    [Fact]
    public void AcceptanceAndRejectionNeverAuthorizeTradingOrScientificValidation()
    {
        foreach(var decision in new[]{"ACCEPT_FOR_FURTHER_REVIEW","REJECT"})
        {
            var result=RacHumanScientificDecision.Inspect(Request with {Decision=decision},Packet,"human-1",true);
            Assert.Equal(decision=="REJECT"?"HUMAN_REJECTION_READY":"HUMAN_REVIEW_ACCEPTANCE_READY",result.State);
            Assert.Equal("human-1",result.ReviewerId);
            Assert.Equal(Hash,result.PacketDigest);
            Assert.False(result.ScientificValidated);
            Assert.False(result.SharingAuthorized);
            Assert.False(result.TradingAuthorized);
        }
    }
    [Fact]
    public void MissingHumanAuthorizationAndStalePacketsAreBlocked()
    {
        Assert.Equal("HUMAN_AUTHORIZATION_REQUIRED",RacHumanScientificDecision.Inspect(Request,Packet,"ana",false).State);
        Assert.Equal("HUMAN_AUTHORIZATION_REQUIRED",RacHumanScientificDecision.Inspect(Request,Packet,null,true).State);
        Assert.Equal("PACKET_NOT_CURRENT",RacHumanScientificDecision.Inspect(Request with {PacketDigest=new string('B',64)},Packet,"human-1",true).State);
        Assert.Equal("PACKET_NOT_CURRENT",RacHumanScientificDecision.Inspect(Request,Packet with {State="BLOCKED"},"human-1",true).State);
    }
    [Fact]
    public void InvalidDecisionAndMissingJustificationAreBlocked()
    {
        Assert.Equal("INVALID_DECISION",RacHumanScientificDecision.Inspect(Request with {Decision="APPROVE_TRADING"},Packet,"human-1",true).State);
        Assert.Equal("INVALID_DECISION",RacHumanScientificDecision.Inspect(Request with {Justification=""},Packet,"human-1",true).State);
        Assert.Equal("INVALID_DECISION",RacHumanScientificDecision.Inspect(Request with {Justification=new string('x',4001)},Packet,"human-1",true).State);
    }
}
