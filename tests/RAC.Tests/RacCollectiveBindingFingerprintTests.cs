using RAC.Infrastructure;
using RAC.Domain;
namespace RAC.Tests;
public sealed class RacCollectiveBindingFingerprintTests
{
    [Fact]
    public void SameIdentifierWithChangedContentHasDifferentFingerprint()
    {
        var memory=new RacCollectiveMemoryRecord {Id=Guid.NewGuid()};
        var source=new ResearchKnowledgeRecord {Id=1,Doi="10.1234/test",Evidence="original"};
        var first=RacCollectiveReviewBinding.Fingerprint(memory,source);
        Assert.Equal(64,first.Length);
        Assert.Equal(first,RacCollectiveReviewBinding.Fingerprint(memory,source));
        source.Evidence="changed";
        Assert.NotEqual(first,RacCollectiveReviewBinding.Fingerprint(memory,source));
        source.Evidence="original";
        memory.RegisteredBy="changed";
        Assert.NotEqual(first,RacCollectiveReviewBinding.Fingerprint(memory,source));
    }
}
