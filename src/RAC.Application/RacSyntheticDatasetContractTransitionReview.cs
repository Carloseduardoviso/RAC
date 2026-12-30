using System.Security.Cryptography;
using System.Text.Json;
using Inventory = RAC.Application.RacSyntheticDatasetDeclarationInventory;
using Registry = RAC.Application.RacSyntheticDataContractRegistry;
using Archive = RAC.Application.RacSyntheticPointInTimeArchive;
using Lineage = RAC.Application.RacSyntheticDatasetLineageQuery;
using Contract = RAC.Application.RacSyntheticDataContractComparison.Contract;

namespace RAC.Application;

/// <summary>
/// Read-only compatibility history for an explicitly selected fictional dataset and
/// historical snapshot. A declared candidate version is not presumed historical
/// or activated; adjacent comparisons are not runtime or payload verification.
/// </summary>
public static class RacSyntheticDatasetContractTransitionReview
{
    public sealed record Report(Lineage.Report Lineage,int? RequestedTargetVersion,Contract? TargetContract,
        string Status,int? BreakingTransitions,IReadOnlyList<Registry.Transition> Transitions,string EvidenceSha256)
    {
        public bool RuntimeCompatibilityVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool SchemaActivated=>false;
    }

    public static Report Inspect(IReadOnlyList<Inventory.Entry> catalog,Registry.Registry registry,
        Lineage.Binding binding,Archive.ArchivedSnapshot archive,int? targetVersion)
    {
        var lineage=Lineage.Inspect(catalog,registry,binding,archive);
        var source=lineage.SelectedContract;
        if(targetVersion is <1 or >1_000_000||targetVersion.HasValue&&targetVersion.Value<source.Version)
            throw new ArgumentException("Invalid forward fictional target version.",nameof(targetVersion));

        Contract? target=null;
        Registry.Transition[] transitions=[];
        int? breaking=null;
        string status="TARGET_UNDECLARED";
        if(targetVersion.HasValue)
        {
            target=registry.Find(source.Id,targetVersion.Value);
            if(target is null)
                status="TARGET_VERSION_UNAVAILABLE";
            else if(target.Version==source.Version)
            {
                status="SAME_DECLARATION";
                breaking=0;
            }
            else
            {
                // Registry already validates contiguous histories and computes each
                // adjacent comparison. Only select the explicit forward interval.
                transitions=registry.Transitions.Where(t=>t.Id==source.Id&&
                    t.FromVersion>=source.Version&&t.ToVersion<=target.Version)
                    .OrderBy(t=>t.FromVersion).ToArray();
                if(transitions.Length!=target.Version-source.Version)
                    throw new InvalidOperationException("Incomplete fictional transition history.");
                breaking=transitions.Count(x=>!x.Comparison.BackwardCompatible);
                status=breaking==0?"DECLARED_CHAIN_COMPATIBLE":"DECLARED_CHAIN_HAS_BREAKING_CHANGE";
            }
        }

        var evidence=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_DATASET_CONTRACT_TRANSITION_REVIEW_V1",
            LineageEvidenceSha256=lineage.EvidenceSha256,RequestedTargetVersion=targetVersion,
            TargetContract=target,Status=status,BreakingTransitions=breaking,
            Transitions=transitions.Select(t=>new{t.Id,t.FromVersion,t.ToVersion,t.Comparison.EvidenceSha256}).ToArray()
        })));
        return new(lineage,targetVersion,target,status,breaking,Array.AsReadOnly(transitions),evidence);
    }
}