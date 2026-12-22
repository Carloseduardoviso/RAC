using RAC.Application;

namespace RAC.Tests;

public sealed class RacProjectDeliveryPlanningTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly string[] Known=["22.04","22.05","22.06","22.08"];
    private static RacProjectDeliveryItem Item(string id,string requirement,int hours,string[] dependencies)=>
        new(id,requirement,"owner-"+id,"Deliver "+id,Now.AddHours(6),hours,dependencies,["build","test"]);
    private static readonly RacProjectDeliveryItem[] Items=[
        Item("a","22.04",2,[]),Item("b","22.05",3,["a"]),
        Item("c","22.06",5,["a"]),Item("d","22.08",1,["b","c"])];
    private static RacProjectAcceptanceEvidence Evidence(string task,string criterion,int nonce)=>
        new(task,criterion,"reviewer",nonce.ToString("X64"),true,Now.AddMinutes(-1));

    [Fact]
    public void PlansCriticalPathAndDeadlineWhileMissingAcceptanceBlocksDependents()
    {
        var report=RacProjectDeliveryPlanning.Evaluate(Known,Items,[Evidence("a","build",1),Evidence("a","test",2)],Now);
        Assert.Equal("PLANNING_ONLY",report.Status);
        Assert.Equal(8,report.EstimatedCriticalHours);
        Assert.Equal(new[]{"a","c","d"},report.CriticalPath);
        var a=Assert.Single(report.Deliveries,x=>x.Id=="a");
        Assert.Equal("DECLARED_ACCEPTED_NOT_HOMOLOGATED",a.Status);
        var b=Assert.Single(report.Deliveries,x=>x.Id=="b");
        Assert.Equal("AWAITING_ACCEPTANCE_EVIDENCE",b.Status);
        Assert.Equal(5,b.EarliestFinishHours);
        var d=Assert.Single(report.Deliveries,x=>x.Id=="d");
        Assert.Equal("BLOCKED_DEPENDENCY",d.Status);
        Assert.Equal(new[]{"b","c"},d.BlockedBy);
        Assert.True(d.EstimatedDeadlineExceeded);
        Assert.False(report.ExecutionAuthorized);
        Assert.False(report.HomologationAuthorized);
        Assert.False(report.GitSynchronizationAuthorized);
        Assert.Equal(report.EvidenceSha256,RacProjectDeliveryPlanning.Evaluate(Known.Reverse().ToArray(),
            Items.Reverse().ToArray(),[Evidence("a","test",2),Evidence("a","build",1)],Now).EvidenceSha256);
    }

    [Fact]
    public void EvidenceCannotBypassDependencyAndRejectionMustRemainVisible()
    {
        var report=RacProjectDeliveryPlanning.Evaluate(Known,Items,
            [Evidence("a","build",1),Evidence("a","test",2) with {Accepted=false},
             Evidence("b","build",3),Evidence("b","test",4)],Now);
        Assert.Equal("ACCEPTANCE_REJECTED",Assert.Single(report.Deliveries,x=>x.Id=="a").Status);
        var b=Assert.Single(report.Deliveries,x=>x.Id=="b");
        Assert.Equal("BLOCKED_DEPENDENCY",b.Status);
        Assert.Equal(2,b.DeclaredAcceptedCriteria);
        Assert.Equal(new[]{"a"},b.BlockedBy);
        Assert.Equal("BLOCKED_DEPENDENCY",Assert.Single(report.Deliveries,x=>x.Id=="d").Status);
    }

    [Fact]
    public void InvalidGraphCannotProduceEstimatedPathOrReadyTasks()
    {
        var cycle=Items.Select(x=>x.Id=="a"?x with{Dependencies=["d"]}:x).ToArray();
        var result=RacProjectDeliveryPlanning.Evaluate(Known,cycle,[],Now);
        Assert.Equal("INVALID_PLAN",result.Status);
        Assert.Contains("DEPENDENCY_CYCLE",result.Reasons);
        Assert.Empty(result.Deliveries);
        Assert.Null(result.EstimatedCriticalHours);
        var missing=Items.Select(x=>x.Id=="a"?x with{Dependencies=["unknown"]}:x).ToArray();
        Assert.Contains("UNKNOWN_DEPENDENCY",RacProjectDeliveryPlanning.Evaluate(Known,missing,[],Now).Reasons);
        var badRequirement=Items.Select(x=>x.Id=="a"?x with{RequirementId="99.99"}:x).ToArray();
        Assert.Contains("UNKNOWN_MASTER_REQUIREMENT",RacProjectDeliveryPlanning.Evaluate(Known,badRequirement,[],Now).Reasons);
    }

    [Fact]
    public void StructuralAndReviewEvidenceErrorsFailClosed()
    {
        Assert.Throws<ArgumentException>(()=>RacProjectDeliveryPlanning.Evaluate(Known,[Items[0],Items[0]],[],Now));
        Assert.Throws<ArgumentException>(()=>RacProjectDeliveryPlanning.Evaluate(Known,[Items[0] with {EstimatedHours=0}],[],Now));
        var invalid=RacProjectDeliveryPlanning.Evaluate(Known,Items,[Evidence("a","build",1) with {ReviewerId="owner-a"},
            Evidence("a","build",2),Evidence("b","unlisted",3),Evidence("c","test",4) with {ReviewedUtc=Now.AddMinutes(1)}],Now);
        Assert.Equal("INVALID_EVIDENCE",invalid.Status);
        Assert.Contains("SELF_REVIEW",invalid.Reasons);
        Assert.Contains("DUPLICATE_CRITERION_REVIEW",invalid.Reasons);
        Assert.Contains("UNKNOWN_CRITERION",invalid.Reasons);
        Assert.Contains("INVALID_REVIEW_TIME",invalid.Reasons);
        Assert.Empty(invalid.Deliveries);
    }
}
