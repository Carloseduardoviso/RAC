using RAC.Application;
namespace RAC.Tests;
public class PaperRecoveryApprovalTests
{
    [Fact]
    public void MissingApprovalIsRejectedAndTwoMinuteBoundaryIsExplicit()
    {
        var now=DateTimeOffset.UtcNow;
        Assert.Throws<InvalidOperationException>(()=>
            PaperRecoveryApproval.Validate(null,"reviewer",true,1,"DOTUSDT","v",now));
        var exact=new PaperRecoveryApproval.Evidence("reviewer",1,"DOTUSDT","v",
            now.AddMinutes(-2),Guid.NewGuid());
        PaperRecoveryApproval.Validate(exact,"reviewer",true,1,"DOTUSDT","v",now);
        Assert.Throws<InvalidOperationException>(()=>
            PaperRecoveryApproval.Validate(exact,"reviewer",true,1,"DOTUSDT","v",
                now.AddMinutes(2).AddTicks(1)));
    }
    [Theory]
    [InlineData("valid")]
    [InlineData("unauthorized")]
    [InlineData("reviewer")]
    [InlineData("position")]
    [InlineData("symbol")]
    [InlineData("version")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("empty-id")]
    public void ValidatesBoundEvidence(string scenario)
    {
        var now=DateTimeOffset.UtcNow;
        var evidence=new PaperRecoveryApproval.Evidence("reviewer",1,"DOTUSDT","version",now,Guid.NewGuid());
        evidence=scenario switch {
            "reviewer"=>evidence with {Reviewer="other"},
            "position"=>evidence with {PositionId=2},
            "symbol"=>evidence with {Symbol="BTCUSDT"},
            "version"=>evidence with {AccountVersion="old"},
            "expired"=>evidence with {IssuedUtc=now.AddMinutes(-3)},
            "future"=>evidence with {IssuedUtc=now.AddSeconds(1)},
            "empty-id"=>evidence with {ApprovalId=Guid.Empty},
            _=>evidence
        };
        void Validate()=>PaperRecoveryApproval.Validate(evidence,"reviewer",scenario!="unauthorized",1,"DOTUSDT","version",now);
        if(scenario=="valid")Validate();
        else Assert.Throws<InvalidOperationException>(Validate);
    }
}
