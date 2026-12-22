using RAC.Application;
using System.Globalization;
using System.Text.Json;
namespace RAC.Tests;

public sealed class ResearchExperimentCatalogTests
{
    [Fact]
    public void FullCatalogIsVersionedCompleteAndResearchOnly()
    {
        var c = ResearchExperimentCatalog.Create();
        Assert.Equal(1, c.SchemaVersion);
        Assert.Equal("REPLAY_V1", c.EngineVersion);
        Assert.Equal("RESEARCH_ONLY", c.Mode);
        Assert.False(c.TradingAuthorized);
        Assert.False(c.Executed);
        Assert.Equal(288, c.Entries.Count);
        Assert.Equal(288, c.Entries.Select(x=>x.Id).Distinct().Count());
        Assert.All(c.Entries, e => {
            Assert.Equal(ResearchExperimentIdentity.Create(e.Row), e.Id);
            Assert.False(e.Row.Parameters.TradingAuthorized);
        });
        Assert.True(ResearchExperimentCatalog.Verify(c));
    }

    [Fact]
    public void CatalogIdentityIsStableAcrossOrderAndCulture()
    {
        var c = ResearchExperimentCatalog.Create(["XYZUSDT","ABCUSDT"]);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
            var reversed = ResearchExperimentCatalog.Create(["ABCUSDT","XYZUSDT"]);
            Assert.Equal(c.CatalogId, reversed.CatalogId);
            Assert.Equal(c.Entries, reversed.Entries);
        }
        finally { CultureInfo.CurrentCulture = previous; }
        Assert.NotEqual(c.CatalogId, ResearchExperimentCatalog.Create(["ABCUSDT"]).CatalogId);
        Assert.Equal(48,c.Entries.Count);
    }

    [Fact]
    public void VerificationRejectsMissingDuplicateReboundOrUnsafeCatalog()
    {
        string[] symbols=["ABCUSDT","XYZUSDT"];
        var c = ResearchExperimentCatalog.Create(symbols);
        Assert.True(ResearchExperimentCatalog.Verify(c,symbols));
        Assert.False(ResearchExperimentCatalog.Verify(c,["ABCUSDT"]));
        Assert.False(ResearchExperimentCatalog.Verify(c with {Entries=c.Entries.Skip(1).ToArray()},symbols));
        Assert.False(ResearchExperimentCatalog.Verify(c with {Entries=c.Entries.Skip(1).Append(c.Entries[1]).ToArray()},symbols));
        Assert.False(ResearchExperimentCatalog.Verify(c with {EngineVersion="UNKNOWN"},symbols));
        Assert.False(ResearchExperimentCatalog.Verify(c with {TradingAuthorized=true},symbols));
        Assert.False(ResearchExperimentCatalog.Verify(c with {Executed=true},symbols));
        var altered=c.Entries.ToArray();
        altered[0]=altered[0] with {Row=altered[0].Row with {Parameters=altered[0].Row.Parameters with {ExposurePct=99}}};
        Assert.False(ResearchExperimentCatalog.Verify(c with {Entries=altered},symbols));
        Assert.False(ResearchExperimentCatalog.Verify(c with {CatalogId=new string('0',64)},symbols));
        Assert.False(ResearchExperimentCatalog.Verify(c with {Entries=null!},symbols));
        Assert.False(ResearchExperimentCatalog.Verify(null,symbols));
    }

    [Fact]
    public void JsonRoundTripRetainsCompleteCatalogAndInvalidUniverseFails()
    {
        string[] symbols=["ABCUSDT"];
        var c=ResearchExperimentCatalog.Create(symbols);
        var decoded=JsonSerializer.Deserialize<ResearchExperimentCatalog.Catalog>(JsonSerializer.Serialize(c));
        Assert.True(ResearchExperimentCatalog.Verify(decoded,symbols));
        Assert.Throws<ArgumentException>(()=>ResearchExperimentCatalog.Create(["ABCUSDT","ABCUSDT"]));
        Assert.Throws<ArgumentException>(()=>ResearchExperimentCatalog.Create(["abcusdt"]));
    }
}
