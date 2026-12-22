using RAC.Application;

namespace RAC.Tests;

public sealed class RacInfrastructureFaultDomainAssessmentTests
{
    private static RacInfrastructureService Service(string id,int minimum,string[] domains,params string[] dependencies)
        =>new(id,minimum,domains.Select((domain,index)=>new RacInfrastructureReplica($"{id}-{index}",domain)).ToArray(),dependencies);
    private static RacInfrastructureService Database()=>Service("db",2,["a","b","c"]);
    private static RacInfrastructureService Api()=>Service("api",1,["a","b"],"db");
    private static RacInfrastructureService Web()=>Service("web",1,["b","c"],"api");

    [Fact]
    public void ThreeIndependentDomainsAndTransitiveDependenciesMeetDeclaredNMinusOne()
    {
        var r=RacInfrastructureFaultDomainAssessment.Assess([Web(),Database(),Api()]);
        Assert.Equal("SYNTHETIC_N_MINUS_ONE_MET",r.Status);
        Assert.True(r.DeclaredSingleDomainTolerance);
        Assert.Equal(3,r.DomainScenarios.Count);
        Assert.All(r.DomainScenarios,s=>Assert.All(s.Services,x=>Assert.True(x.Available)));
        Assert.False(r.OperationalAvailabilityVerified);
        Assert.False(r.FailoverVerified);
        Assert.False(r.QuorumVerified);
        Assert.False(r.InfrastructureChangeAuthorized);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void ColocatedReplicasFailTogetherAndDependentServicesAreUnavailable()
    {
        var r=RacInfrastructureFaultDomainAssessment.Assess([Service("db",2,["a","a","b"]),Api(),Web()]);
        Assert.Equal("SYNTHETIC_N_MINUS_ONE_NOT_MET",r.Status);
        Assert.False(r.DeclaredSingleDomainTolerance);
        var loss=Assert.Single(r.DomainScenarios,x=>x.LostDomain=="a");
        var db=Assert.Single(loss.Services,x=>x.ServiceId=="db");
        Assert.Equal(1,db.SurvivingReplicas);
        Assert.False(db.Available);
        Assert.Contains("LOCAL_MINIMUM_NOT_MET",db.Reasons);
        var api=Assert.Single(loss.Services,x=>x.ServiceId=="api");
        Assert.Equal(1,api.SurvivingReplicas);
        Assert.False(api.Available);
        Assert.Contains("db",api.BlockingDependencies);
        var web=Assert.Single(loss.Services,x=>x.ServiceId=="web");
        Assert.Contains("api",web.BlockingDependencies);
        Assert.False(web.Available);
    }

    [Fact]
    public void SingleDomainNeverConfersToleranceEvenWithManyReplicas()
    {
        var r=RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a","a","a"])]);
        Assert.False(r.DeclaredSingleDomainTolerance);
        var loss=Assert.Single(r.DomainScenarios);
        Assert.Equal(0,Assert.Single(loss.Services).SurvivingReplicas);
    }

    [Fact]
    public void BothLocalShortageAndDependencyLossRemainVisible()
    {
        var r=RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a"]),Service("api",1,["a"],"db")]);
        var api=Assert.Single(Assert.Single(r.DomainScenarios).Services,x=>x.ServiceId=="api");
        Assert.Contains("LOCAL_MINIMUM_NOT_MET",api.Reasons);
        Assert.Contains("DEPENDENCY_UNAVAILABLE",api.Reasons);
        Assert.Contains("db",api.BlockingDependencies);
    }

    [Fact]
    public void CanonicalReportDoesNotDependOnInputOrder()
    {
        var db=Database();
        var api=Service("api",1,["a","b"],"db","queue");
        var queue=Service("queue",1,["a","b"]);
        var a=RacInfrastructureFaultDomainAssessment.Assess([db,api,queue]);
        var b=RacInfrastructureFaultDomainAssessment.Assess([queue,api with {
            Replicas=api.Replicas.Reverse().ToArray(),Dependencies=api.Dependencies.Reverse().ToArray()
        },db with {Replicas=db.Replicas.Reverse().ToArray()}]);
        Assert.Equal(a.TopologySha256,b.TopologySha256);
        Assert.Equal(a.AssessmentSha256,b.AssessmentSha256);
        var changed=RacInfrastructureFaultDomainAssessment.Assess([db,api,queue with {MinimumAvailable=2}]);
        Assert.NotEqual(a.TopologySha256,changed.TopologySha256);
        Assert.NotEqual(a.AssessmentSha256,changed.AssessmentSha256);
    }

    [Fact]
    public void InvalidOrAmbiguousTopologyIsRejected()
    {
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Database(),Database()]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",0,["a"])]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",2,["a"])]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a"],"missing")]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a"],"db")]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a"],"api"),Api()]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a"],"api","api"),Service("api",1,["a"])]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a"]) with {Replicas=[new("duplicate","a"),new("duplicate","b")]}]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["a"]),Service("api",1,["a"]) with {Replicas=[new("db-0","b")]}]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("http://real-host",1,["a"])]));
        Assert.Throws<ArgumentException>(()=>RacInfrastructureFaultDomainAssessment.Assess([Service("db",1,["A"])]));
    }
}
