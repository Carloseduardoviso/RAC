using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Declared synthetic topology only, never actual inventory or a failover command.
public sealed record RacInfrastructureReplica(string ReplicaId,string DomainId);
public sealed record RacInfrastructureService(string ServiceId,int MinimumAvailable,
    IReadOnlyList<RacInfrastructureReplica> Replicas,IReadOnlyList<string> Dependencies);
public sealed record RacInfrastructureServiceImpact(string ServiceId,int SurvivingReplicas,int MinimumAvailable,
    bool Available,IReadOnlyList<string> BlockingDependencies,IReadOnlyList<string> Reasons);
public sealed record RacInfrastructureDomainScenario(string LostDomain,IReadOnlyList<RacInfrastructureServiceImpact> Services);
public sealed record RacInfrastructureFaultAssessment(string Status,bool DeclaredSingleDomainTolerance,
    IReadOnlyList<RacInfrastructureDomainScenario> DomainScenarios,string TopologySha256,string AssessmentSha256)
{
    public bool OperationalAvailabilityVerified=>false;
    public bool FailoverVerified=>false;
    public bool QuorumVerified=>false;
    public bool InfrastructureChangeAuthorized=>false;
    public bool TradingAuthorized=>false;
}

public static class RacInfrastructureFaultDomainAssessment
{
    private const int MaxServices=100;
    private const int MaxReplicas=1000;
    private const int MaxDomains=100;
    private const int MaxLinks=2000;

    public static RacInfrastructureFaultAssessment Assess(IReadOnlyList<RacInfrastructureService> topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        if(topology.Count is <1 or >MaxServices)throw Invalid();
        var serviceIds=new HashSet<string>(StringComparer.Ordinal);
        var replicaIds=new HashSet<string>(StringComparer.Ordinal);
        var domains=new SortedSet<string>(StringComparer.Ordinal);
        var canonical=new List<RacInfrastructureService>();
        var links=0;
        foreach(var service in topology)
        {
            if(service is null||!ValidId(service.ServiceId)||!serviceIds.Add(service.ServiceId)||
                service.Replicas is null||service.Replicas.Count is <1 or >MaxReplicas||
                service.MinimumAvailable<1||service.MinimumAvailable>service.Replicas.Count||
                service.Dependencies is null||service.Dependencies.Count>MaxServices)
                throw Invalid();
            var localDependencies=new HashSet<string>(StringComparer.Ordinal);
            foreach(var dependency in service.Dependencies)
            {
                if(!ValidId(dependency)||dependency==service.ServiceId||!localDependencies.Add(dependency)||++links>MaxLinks)
                    throw Invalid();
            }
            foreach(var replica in service.Replicas)
            {
                if(replica is null||!ValidId(replica.ReplicaId)||!ValidId(replica.DomainId)||
                    !replicaIds.Add(replica.ReplicaId)||replicaIds.Count>MaxReplicas)
                    throw Invalid();
                domains.Add(replica.DomainId);
                if(domains.Count>MaxDomains)throw Invalid();
            }
            canonical.Add(service with {
                Replicas=Array.AsReadOnly(service.Replicas.OrderBy(x=>x.ReplicaId,StringComparer.Ordinal).ToArray()),
                Dependencies=Array.AsReadOnly(service.Dependencies.OrderBy(x=>x,StringComparer.Ordinal).ToArray())
            });
        }
        canonical.Sort((a,b)=>StringComparer.Ordinal.Compare(a.ServiceId,b.ServiceId));
        var byId=canonical.ToDictionary(x=>x.ServiceId,StringComparer.Ordinal);
        var visit=new Dictionary<string,int>(StringComparer.Ordinal);
        var ordered=new List<RacInfrastructureService>();
        void Visit(RacInfrastructureService service)
        {
            if(visit.TryGetValue(service.ServiceId,out var state))
            {
                if(state==1)throw Invalid();
                return;
            }
            visit[service.ServiceId]=1;
            foreach(var dependency in service.Dependencies)
            {
                if(!byId.TryGetValue(dependency,out var required))throw Invalid();
                Visit(required);
            }
            visit[service.ServiceId]=2;
            ordered.Add(service);
        }
        foreach(var service in canonical)Visit(service);

        var scenarios=new List<RacInfrastructureDomainScenario>();
        foreach(var domain in domains)
        {
            var impacts=new Dictionary<string,RacInfrastructureServiceImpact>(StringComparer.Ordinal);
            foreach(var service in ordered)
            {
                var remaining=service.Replicas.Count(x=>x.DomainId!=domain);
                var blockers=service.Dependencies.Where(x=>!impacts[x].Available).ToArray();
                var reasons=new List<string>();
                if(remaining<service.MinimumAvailable)reasons.Add("LOCAL_MINIMUM_NOT_MET");
                if(blockers.Length>0)reasons.Add("DEPENDENCY_UNAVAILABLE");
                impacts.Add(service.ServiceId,new(service.ServiceId,remaining,service.MinimumAvailable,
                    reasons.Count==0,Array.AsReadOnly(blockers),reasons.AsReadOnly()));
            }
            scenarios.Add(new(domain,Array.AsReadOnly(canonical.Select(x=>impacts[x.ServiceId]).ToArray())));
        }

        var topologyHash=Hash(new {Schema="RAC_SYNTHETIC_TOPOLOGY_V1",Services=canonical});
        var tolerates=scenarios.All(x=>x.Services.All(s=>s.Available));
        var status=tolerates?"SYNTHETIC_N_MINUS_ONE_MET":"SYNTHETIC_N_MINUS_ONE_NOT_MET";
        var assessmentHash=Hash(new {Schema="RAC_SYNTHETIC_N_MINUS_ONE_V1",TopologySha256=topologyHash,
            Status=status,DomainScenarios=scenarios});
        return new(status,tolerates,scenarios.AsReadOnly(),topologyHash,assessmentHash);
    }

    private static ArgumentException Invalid()=>new("Invalid or ambiguous declared synthetic topology.");
    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&char.IsAsciiLetterOrDigit(value[0])&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
