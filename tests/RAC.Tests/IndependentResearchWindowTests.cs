using RAC.Application;
using Xunit;
namespace RAC.Tests;
public class IndependentResearchWindowTests
{
    [Fact] public void V2IsProspectiveAndPreservesLegacyWindow()
    {
        var v1=IndependentResearchWindow.V1;
        var v2=IndependentResearchWindow.V2;
        var december=new DateTimeOffset(2026,12,1,0,0,0,TimeSpan.Zero);
        Assert.False(v1.CanFreeze(december));
        Assert.True(v2.CanFreeze(december));
        Assert.False(v2.CanFreeze(december.AddTicks(-1)));
        Assert.False(v2.CanFreeze(december.AddMonths(1)));
        Assert.False(v2.ContainsMonth(new DateOnly(2026,12,1)));
        Assert.True(v2.ContainsMonth(new DateOnly(2027,6,1)));
        Assert.False(v2.IsComplete(new DateTimeOffset(2027,7,1,0,0,0,TimeSpan.Zero).AddTicks(-1)));
        Assert.True(v2.IsComplete(new DateTimeOffset(2027,7,1,0,0,0,TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2027,6,1),v1.End);
    }
    [Fact] public void VersionedFreezeRejectsWrongWindow()
    {
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var engine=ResearchEngineCatalog.Current.Id;
        var hash=new string('A',64);
        var november=new DateTimeOffset(2026,11,25,0,0,0,TimeSpan.Zero);
        var december=november.AddMonths(1);
        Assert.Equal(IndependentResearchFreeze.Create(row,engine,hash,november),IndependentResearchFreeze.Create(row,engine,hash,november,IndependentResearchWindow.V1));
        Assert.Throws<ArgumentException>(()=>IndependentResearchFreeze.Create(row,engine,hash,december));
        Assert.Throws<ArgumentException>(()=>IndependentResearchFreeze.Create(row,engine,hash,november,IndependentResearchWindow.V2));
        Assert.NotEqual(IndependentResearchFreeze.Create(row,engine,hash,november),IndependentResearchFreeze.Create(row,engine,hash,december,IndependentResearchWindow.V2));
    }
    [Fact] public void FreezeIdentityBindsExplicitWindow()
    {
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var engine=ResearchEngineCatalog.Current.Id;
        var manifest=new string('A',64);
        var november=new DateTimeOffset(2026,11,30,0,0,0,TimeSpan.Zero);
        var december=november.AddDays(1);
        Assert.Equal(IndependentResearchFreeze.Create(row,engine,manifest,november),IndependentResearchFreeze.Create(row,engine,manifest,november,IndependentResearchWindow.V1));
        Assert.Throws<ArgumentException>(()=>IndependentResearchFreeze.Create(row,engine,manifest,december));
        var id=IndependentResearchFreeze.Create(row,engine,manifest,december,IndependentResearchWindow.V2);
        Assert.Equal(64,id.Length);
        Assert.Throws<ArgumentException>(()=>IndependentResearchFreeze.Create(row,engine,manifest,december.AddMonths(1),IndependentResearchWindow.V2));
        Assert.Throws<ArgumentException>(()=>IndependentResearchFreeze.Create(row,engine,manifest,december,new IndependentResearchWindow("CUSTOM",new DateOnly(2027,1,1))));
    }
    [Fact] public void GateRejectsMixedWindowsAndEarlyApproval()
    {
        var window=IndependentResearchWindow.V2;
        var rows=Enumerable.Range(0,6).SelectMany(i=>new[]{.0015m,.003m}.Select(cost=>new IndependentResearchGate.Evidence(window.Start.AddMonths(i),cost,5,3m,1m,1m,false))).ToArray();
        var end=new DateTimeOffset(2027,7,1,0,0,0,TimeSpan.Zero);
        Assert.Empty(IndependentResearchGate.Evaluate(rows,end,window));
        Assert.Contains("VALIDATION_PERIOD_NOT_COMPLETE",IndependentResearchGate.Evaluate(rows,end.AddTicks(-1),window));
        Assert.Contains("INCOMPLETE_OR_DUPLICATE_EVIDENCE",IndependentResearchGate.Evaluate(rows,end));
    }
    [Fact] public void SharedMonthHasDistinctEvidenceIdentities()
    {
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var hash=new string('A',64);
        var month=new DateOnly(2027,1,1);
        var engine=ResearchExperimentReplay.HistoricalEngineVersion;
        var v1=IndependentResearchArchiveEvidence.ExecutionIdentity(row,hash,month,hash,IndependentResearchWindow.V1);
        var v2=IndependentResearchArchiveEvidence.ExecutionIdentity(row,hash,month,hash,IndependentResearchWindow.V2);
        Assert.Equal(ResearchExperimentExecutionIdentity.Create(row,hash,month,engine),v1);
        Assert.NotEqual(v1,v2);
        Assert.NotEqual(v2,IndependentResearchArchiveEvidence.ExecutionIdentity(row,hash,month,new string('B',64),IndependentResearchWindow.V2));
    }
}
