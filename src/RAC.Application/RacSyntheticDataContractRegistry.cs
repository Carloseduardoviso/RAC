using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticDataContractComparison;

namespace RAC.Application;

/// <summary>Immutable version inventory and adjacent compatibility history for fictional contracts.
/// It records declared incompatibilities; it does not select or activate runtime schemas.</summary>
public static class RacSyntheticDataContractRegistry
{
    public sealed record Transition(string Id,int FromVersion,int ToVersion,Report Comparison);
    public sealed class Registry
    {
        internal Registry(Contract[] contracts, Transition[] transitions,string digest)
        {
            Contracts=Array.AsReadOnly(contracts);
            Transitions=Array.AsReadOnly(transitions);
            EvidenceSha256=digest;
        }
        public IReadOnlyList<Contract> Contracts { get; }
        public IReadOnlyList<Transition> Transitions { get; }
        public string EvidenceSha256 { get; }
        public bool AllTransitionsBackwardCompatible=>Transitions.All(x=>x.Comparison.BackwardCompatible);
        public bool RuntimeChanged=>false;
        public bool DeploymentAuthorized=>false;
        public bool RegistryPersisted=>false;
        public Contract? Find(string id,int version)=>Contracts.FirstOrDefault(x=>x.Id==id&&x.Version==version);
        public Contract? Latest(string id)=>Contracts.LastOrDefault(x=>x.Id==id);
    }

    public static Registry Build(string mode,IReadOnlyList<Contract> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        if(mode!="SYNTHETIC_ONLY"||declarations.Count is <1 or >1000)
            throw new ArgumentException("Invalid fictional registry scope.");
        var contracts=declarations.Select(Normalize)
            .OrderBy(x=>x.Id,StringComparer.Ordinal).ThenBy(x=>x.Version).ToArray();
        var transitions=new List<Transition>();
        foreach(var group in contracts.GroupBy(x=>x.Id,StringComparer.Ordinal))
        {
            var versions=group.ToArray();
            for(int i=0;i<versions.Length;i++)
            {
                if(versions[i].Version!=i+1)
                    throw new ArgumentException("Fictional history must start at one, with no missing or duplicate version.");
                if(i==0)continue;
                var before=versions[i-1];
                var after=versions[i];
                transitions.Add(new(group.Key,before.Version,after.Version,Compare(mode,before,after)));
            }
        }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_CONTRACT_REGISTRY_V1",
            Contracts=contracts,
            Transitions=transitions.Select(x=>new{x.Id,x.FromVersion,x.ToVersion,x.Comparison.EvidenceSha256})
        })));
        return new(contracts,transitions.ToArray(),digest);
    }
}
