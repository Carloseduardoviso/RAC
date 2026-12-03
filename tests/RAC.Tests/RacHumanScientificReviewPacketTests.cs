using RAC.Application;
namespace RAC.Tests;
public sealed class RacHumanScientificReviewPacketTests
{
    private static readonly string Hash=new('A',64);
    private static readonly Guid Memory=Guid.NewGuid();
    private static RacScientificReviewConsensus.Result Consensus()=>RacScientificReviewConsensus.Inspect(Hash,new[]{"ana","rebeca","carlos"}.Select(id=>new RacScientificReviewConsensus.Review(id,Hash,"DOCUMENTED_UNVERIFIED")));
    [Fact]
    public void CompletePacketRequestsInspectionButNeverApproves()
    {
        RacHumanScientificReviewPacket.Declaration[] rows=[new(Guid.NewGuid(),Hash,"DECLARED_UNVERIFIED"),new(Guid.NewGuid(),Hash,"DECLARED_UNVERIFIED")];
        var packet=RacHumanScientificReviewPacket.Prepare(Memory,Hash,Consensus(),rows);
        Assert.Equal("HUMAN_INSPECTION_REQUIRED",packet.State);
        Assert.Matches("^[A-F0-9]{64}$",packet.Digest!);
        Assert.Equal(packet.Digest,RacHumanScientificReviewPacket.Prepare(Memory,Hash,Consensus(),rows.Reverse().ToArray()).Digest);
        Assert.NotEqual(packet.Digest,RacHumanScientificReviewPacket.Prepare(Memory,Hash,Consensus(),rows.Take(1).ToArray()).Digest);
        Assert.False(packet.ScientificValidated);
        Assert.False(packet.SharingAuthorized);
        Assert.False(packet.TradingAuthorized);
    }
    [Fact]
    public void MissingStaleConflictingOrDuplicateDeclarationsBlock()
    {
        var valid=new RacHumanScientificReviewPacket.Declaration(Guid.NewGuid(),Hash,"DECLARED_UNVERIFIED");
        Assert.Equal("BLOCKED",RacHumanScientificReviewPacket.Prepare(Memory,Hash,Consensus(),[]).State);
        Assert.Equal("BLOCKED",RacHumanScientificReviewPacket.Prepare(Memory,Hash,Consensus(),[valid with {SourceSha256=new string('B',64)}]).State);
        Assert.Equal("BLOCKED",RacHumanScientificReviewPacket.Prepare(Memory,Hash,Consensus(),[valid,valid]).State);
        Assert.Equal("BLOCKED",RacHumanScientificReviewPacket.Prepare(Memory,Hash,Consensus(),[valid,valid with {Id=Guid.NewGuid(),State="SCREENING_BLOCKED"}]).State);
        Assert.Equal("BLOCKED",RacHumanScientificReviewPacket.Prepare(Memory,Hash,RacScientificReviewConsensus.Inspect(Hash,[]),[valid]).State);
    }
}
