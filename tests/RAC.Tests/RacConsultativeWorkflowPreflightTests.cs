using RAC.Application;

namespace RAC.Tests;

public sealed class RacConsultativeWorkflowPreflightTests
{
    private static readonly Guid WorkflowId=Guid.Parse("0bba7d02-a958-41df-ab82-b4950adc911e");
    private static RacConsultativeWorkflowPreflight.Node Node(string id,string kind,string sender,string recipient,
        string activity,int timeout,int attempts,params string[] dependencies) =>
        new(id,kind,sender,recipient,activity,timeout,attempts,dependencies);

    private static RacConsultativeWorkflowPreflight.Node[] Valid() =>
    [
        Node("req-market","TaskRequest","rebeca","daniel","MARKET_DISCOVERY",60,2),
        Node("rep-market","Report","daniel","rebeca","MARKET_DISCOVERY",30,1,"req-market"),
        Node("req-capital","TaskRequest","carlos","rafael","CAPITAL_ANALYSIS",60,2,"rep-market"),
        Node("rep-capital","Report","rafael","carlos","CAPITAL_ANALYSIS",30,1,"req-capital"),
        Node("risk","RiskNotice","carlos","ana","RISK_NOTICE",20,1,"rep-capital","rep-market"),
        Node("review","ConsultativeReview","ana","","CONSULTATIVE_REVIEW",20,1,"risk")
    ];

    private static RacConsultativeWorkflowPreflight.Result Assess(
        RacConsultativeWorkflowPreflight.Node[] nodes,int revision=1,string? previous=null,Guid? id=null) =>
        RacConsultativeWorkflowPreflight.Assess(new(id??WorkflowId,revision,previous,nodes));

    [Fact]
    public void Complete_workflow_reuses_schedule_and_route_then_risk_and_consultative_review()
    {
        var result=Assess(Valid());
        Assert.Equal("CONSULTATIVE_WORKFLOW_PREFLIGHT_ONLY",result.Status);
        Assert.Equal(new[]{"req-market","rep-market","req-capital","rep-capital","risk","review"},result.OrderedNodeIds);
        Assert.Equal(340,result.WorstCaseDeclaredSeconds);
        Assert.Matches("^[0-9A-F]{64}$",result.DeclarationSha256);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.PublicationAuthorized);
        Assert.False(result.RiskApprovalAuthenticated);
        Assert.False(result.TransportAuthorized);
    }

    [Fact]
    public void Canonical_replay_and_version_chain_do_not_depend_on_input_order()
    {
        var nodes=Valid();
        var result=Assess(nodes);
        var shuffled=nodes.Reverse().Select(x=>x with{DependsOn=x.DependsOn.Reverse().ToArray()}).ToArray();
        var replay=Assess(shuffled);
        Assert.Equal(result.DeclarationSha256,replay.DeclarationSha256);
        Assert.Equal(result.OrderedNodeIds,replay.OrderedNodeIds);
        var revised=Assess(nodes,2,result.DeclarationSha256);
        Assert.NotEqual(result.DeclarationSha256,revised.DeclarationSha256);
        nodes[0]=nodes[0] with{TimeoutSeconds=61};
        Assert.NotEqual(result.DeclarationSha256,Assess(nodes).DeclarationSha256);
        Assert.Throws<ArgumentException>(()=>Assess(nodes,0));
        Assert.Throws<ArgumentException>(()=>Assess(nodes,1,result.DeclarationSha256));
        Assert.Throws<ArgumentException>(()=>Assess(nodes,2,null));
        Assert.Throws<ArgumentException>(()=>Assess(nodes,2,result.DeclarationSha256.ToLowerInvariant()));
        Assert.Throws<ArgumentException>(()=>Assess(nodes,id:Guid.Empty));
    }

    [Fact]
    public void Duplicate_unknown_self_or_cyclic_dependency_fails_closed()
    {
        var nodes=Valid();
        var bad=nodes.ToArray();bad[1]=bad[1] with {Id=bad[0].Id};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        bad=nodes.ToArray();bad[2]=bad[2] with {DependsOn=new[]{"missing"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        bad=nodes.ToArray();bad[2]=bad[2] with {DependsOn=new[]{"req-capital"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        bad=nodes.ToArray();bad[2]=bad[2] with {DependsOn=new[]{"rep-market","rep-market"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        // Both dependency edges individually permitted (request depends on a report).
        // Globally they form a cycle and cannot be made executable by sorting.
        bad=nodes.ToArray();bad[0]=bad[0] with {DependsOn=new[]{"rep-capital"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
    }

    [Fact]
    public void Missing_risk_review_dependencies_and_orphan_reports_are_refused()
    {
        var nodes=Valid();
        Assert.Throws<ArgumentException>(()=>Assess(nodes.Where(x=>x.Id!="risk").ToArray()));
        Assert.Throws<ArgumentException>(()=>Assess(nodes.Where(x=>x.Id!="review").ToArray()));
        var bad=nodes.ToArray();bad[4]=bad[4] with{DependsOn=new[]{"rep-market"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        bad=nodes.ToArray();bad[5]=bad[5] with{DependsOn=new[]{"rep-capital"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        bad=nodes.ToArray();bad[3]=bad[3] with{DependsOn=new[]{"req-market"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        bad=nodes.ToArray();bad[3]=bad[3] with{DependsOn=new[]{"req-capital","rep-market"}};
        Assert.Throws<ArgumentException>(()=>Assess(bad));
        Assert.Throws<ArgumentException>(()=>Assess([..nodes,Node("extra","TaskRequest","ana","lucas","EXCHANGE_HEALTH",30,1)]));
        Assert.Throws<ArgumentException>(()=>Assess([..nodes,Node("other-review","ConsultativeReview","ana","","CONSULTATIVE_REVIEW",20,1,"risk")]));
    }

    [Fact]
    public void Unknown_component_activity_or_hierarchy_is_not_a_workflow_node()
    {
        var nodes=Valid();
        var invalid=new[]{
            nodes[0] with{Id="REQ-MARKET"},
            nodes[0] with{Id=" req-market"},
            nodes[0] with{Kind="ExecuteScript"},
            nodes[0] with{Activity="ARBITRARY_CODE"},
            nodes[0] with{Sender="ana"},
            nodes[0] with{Recipient="gabriel"},
            nodes[0] with{Activity="QUANTITATIVE_RESEARCH"},
            nodes[0] with{Kind="CustodyNotice"},
            nodes[1] with{Sender="gabriel"}
        };
        foreach(var badNode in invalid)
        {
            var bad=nodes.ToArray();
            bad[badNode.Kind=="Report"?1:0]=badNode;
            Assert.Throws<ArgumentException>(()=>Assess(bad));
        }
        var invalidRisk=nodes.ToArray();
        invalidRisk[4]=invalidRisk[4] with{Sender="rebeca"};
        Assert.Throws<ArgumentException>(()=>Assess(invalidRisk));
        var invalidReview=nodes.ToArray();
        invalidReview[5]=invalidReview[5] with{Sender="carlos"};
        Assert.Throws<ArgumentException>(()=>Assess(invalidReview));
    }

    [Fact]
    public void Resource_bounds_apply_to_entire_declaration_without_scheduling_work()
    {
        var nodes=Valid();
        var invalid=new[]{
            nodes[0] with{TimeoutSeconds=0},
            nodes[0] with{TimeoutSeconds=301},
            nodes[0] with{Attempts=0},
            nodes[0] with{Attempts=4},
            nodes[0] with{DependsOn=Enumerable.Repeat("rep-capital",33).ToArray()}
        };
        foreach(var badNode in invalid)
        {
            var bad=nodes.ToArray();bad[0]=badNode;
            Assert.Throws<ArgumentException>(()=>Assess(bad));
        }
        var oversized=nodes.Select(x=>x with{TimeoutSeconds=300,Attempts=x.Kind is "TaskRequest" or "Report"?3:1}).ToArray();
        Assert.Throws<ArgumentException>(()=>Assess(oversized));
        nodes[4]=nodes[4] with{Attempts=2};
        Assert.Throws<ArgumentException>(()=>Assess(nodes));
        Assert.Throws<ArgumentException>(()=>Assess(Enumerable.Repeat(Valid()[0],33).ToArray()));
    }
}
