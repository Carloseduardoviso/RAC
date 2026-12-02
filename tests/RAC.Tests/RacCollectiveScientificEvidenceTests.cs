using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveScientificEvidenceTests
{
    [Theory]
    [InlineData("match","TITLE_MENTION_REPRODUCED")]
    [InlineData("doi","DOI_MISMATCH")]
    [InlineData("title","TITLE_MENTION_NOT_REPRODUCED")]
    [InlineData("evidence","TITLE_MENTION_NOT_REPRODUCED")]
    [InlineData("version","UNSUPPORTED_EVIDENCE")]
    [InlineData("level","UNSUPPORTED_EVIDENCE")]
    [InlineData("missing","METADATA_UNAVAILABLE")]
    [InlineData("category","TITLE_MENTION_NOT_REPRODUCED")]
    public void BibliographicReproductionIsNotScientificApproval(string scenario,string expected)
    {
        var record=new ResearchKnowledgeRecord{Doi="10.1234/synthetic",Category="RISK",
            Term="Drawdown",Evidence="drawdown"};
        var publication=new CrossrefPublicationMetadata.Publication(
            "10.1234/SYNTHETIC","A study of drawdown",[],2026);
        if(scenario=="doi") publication=publication with{Doi="10.1234/other"};
        if(scenario=="title") publication=publication with{Title="A study of markets"};
        if(scenario=="evidence") record.Evidence="proven profitable";
        if(scenario=="version") record.ExtractorVersion="2";
        if(scenario=="level") record.EvidenceLevel="VALIDATED";
        if(scenario=="category") record.Category="METHOD";
        Assert.Equal(expected,RacCollectiveScientificEvidence.Inspect(record,
            scenario=="missing"?null:publication));
    }
}
