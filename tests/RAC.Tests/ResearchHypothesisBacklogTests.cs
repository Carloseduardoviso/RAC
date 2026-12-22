using RAC.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchHypothesisBacklogTests
{
    private static readonly string[] Symbols=["ABCUSDT","XYZUSDT"];
    private static GabrielExperimentMatrix.Row[] Rows()=>ResearchExperimentPlan.Build(Symbols).SelectMany(p=>
        Enumerable.Range(5,6).Select(m=>new GabrielExperimentMatrix.Row($"2026-{m:D2}","EXPLORATORY",p.Symbol,p.Parameters,
            p.Symbol=="XYZUSDT"?new(-2m,2m,10,3,1m,1m,false):
            p.Parameters.TemplateId=="MA_CROSS_V1"?new(1m,1m,1,1,1m,1m,false):
            p.Parameters.TemplateId=="MEAN_REVERSION_V1"?new(1m,2m,10,5,1m,1m,true):
            new(1m,1m,10,5,1m,1m,false)))).ToArray();
    private static string Encode(IEnumerable<GabrielExperimentMatrix.Row> rows,bool trading=false)
        =>JsonSerializer.Serialize(new {Mode="RESEARCH_ONLY",TradingAuthorized=trading,IndependentValidation=false,Rows=rows});
    private static string Hash(string json)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void NegativeEvidenceProducesBoundedUnvalidatedResearchQuestions()
    {
        var json=Encode(Rows());var hash=Hash(json);
        var result=ResearchHypothesisBacklog.Create(json,hash,Symbols);
        Assert.Equal(hash,result.SourceSha256);
        Assert.Equal(24,result.StressConfigurations);
        Assert.Equal(4,result.CandidatesForIndependentReview);
        Assert.Equal(3,result.Hypotheses.Count);
        Assert.Equal(20,result.Hypotheses.Sum(x=>x.AffectedConfigurations));
        Assert.Equal(12,result.Hypotheses.Single(x=>x.Reason=="NON_POSITIVE_NET_RETURN").AffectedConfigurations);
        Assert.Equal(4,result.Hypotheses.Single(x=>x.Reason=="UNRESOLVED_POSITIONS").AffectedConfigurations);
        Assert.Equal(4,result.Hypotheses.Single(x=>x.Reason=="INSUFFICIENT_TRADES").AffectedConfigurations);
        Assert.Equal(3,result.Hypotheses.Select(x=>x.Id).Distinct().Count());
        Assert.All(result.Hypotheses,h=>{
            Assert.Equal("HYPOTHESIS_UNVALIDATED",h.Status);
            Assert.False(h.TradingAuthorized);
            Assert.Equal(64,h.Id.Length);
            Assert.NotEmpty(h.Question);
            Assert.NotEmpty(h.ValidationRequirement);
        });
        Assert.False(result.TradingAuthorized);
        Assert.False(result.IndependentValidation);
        Assert.Equal(JsonSerializer.Serialize(result),JsonSerializer.Serialize(ResearchHypothesisBacklog.Create(json,hash,Symbols.Reverse())));
    }

    [Fact]
    public void ChangedSourceOrUnsafeAndIncompleteEvidenceIsRejected()
    {
        var rows=Rows();var json=Encode(rows);var hash=Hash(json);
        Assert.Throws<InvalidDataException>(()=>ResearchHypothesisBacklog.Create(json,new string('0',64),Symbols));
        var partial=Encode(rows.Skip(1));
        Assert.Throws<InvalidDataException>(()=>ResearchHypothesisBacklog.Create(partial,Hash(partial),Symbols));
        var unsafeJson=Encode(rows,true);
        Assert.Throws<InvalidDataException>(()=>ResearchHypothesisBacklog.Create(unsafeJson,Hash(unsafeJson),Symbols));
        Assert.Throws<InvalidDataException>(()=>ResearchHypothesisBacklog.Create(json,hash,["ABCUSDT"]));
    }
}
