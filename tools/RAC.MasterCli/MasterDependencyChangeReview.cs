using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.MasterCli;

/// <summary>
/// Bounded consultative comparison of literal stable-version package declarations at two
/// immutable local Git commits. Never installs, restores, builds, merges or resolves packages.
/// </summary>
public static class MasterDependencyChangeReview
{
    private const string Schema="RAC_DEPENDENCY_CHANGE_REVIEW_V1";

    public sealed record Change(string Project,string PackageId,string? BaselineVersion,
        string? CandidateVersion,string Kind,string Magnitude);

    public sealed record Report(string BaselineCommit,string CandidateCommit,string Status,
        bool ComparisonComplete,string? BaselineInventorySha256,string? CandidateInventorySha256,
        string? ReviewSha256,string? RollbackReferenceCommit,IReadOnlyList<Change> Changes)
    {
        public bool HumanReviewRequired=>true;
        public bool ResolvedGraphVerified=>false;
        public bool LicensesVerified=>false;
        public bool VulnerabilitiesVerified=>false;
        public bool CompatibilityVerified=>false;
        public bool RollbackTested=>false;
        public bool InstallationAuthorized=>false;
        public bool MergeAuthorized=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Query(string root,string baselineCommit,string candidateCommit)
    {
        // Reject symbolic/abbreviated references and identical comparisons before reading.
        if(!MasterPinnedGitMetadata.IsObjectId(baselineCommit)||
            !MasterPinnedGitMetadata.IsObjectId(candidateCommit)||baselineCommit==candidateCommit)
            throw new ArgumentException("Two distinct full lowercase SHA-1 commits are required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        Report Incomplete()=>new(baselineCommit,candidateCommit,"INCOMPARABLE_DECLARATIONS",
            false,null,null,null,null,[]);
        try
        {
            var baseline=MasterDeclaredDependencyInventory.Query(root,baselineCommit);
            if(!Complete(baseline,baselineCommit))return Incomplete();
            var candidate=MasterDeclaredDependencyInventory.Query(root,candidateCommit);
            if(!Complete(candidate,candidateCommit))return Incomplete();

            var left=baseline.Projects.OrderBy(p=>p.Project,StringComparer.Ordinal).ToArray();
            var right=candidate.Projects.OrderBy(p=>p.Project,StringComparer.Ordinal).ToArray();
            // Different project or solution membership is not a comparable inventory.
            if(!left.Select(p=>(p.Project,p.InSolution)).SequenceEqual(
                right.Select(p=>(p.Project,p.InSolution))))return Incomplete();

            var changes=new List<Change>();
            for(int i=0;i<left.Length;i++)
            {
                var old=left[i].Packages.ToDictionary(p=>p.PackageId,StringComparer.OrdinalIgnoreCase);
                var next=right[i].Packages.ToDictionary(p=>p.PackageId,StringComparer.OrdinalIgnoreCase);
                foreach(var id in old.Keys.Concat(next.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x,StringComparer.Ordinal))
                {
                    old.TryGetValue(id,out var prior);
                    next.TryGetValue(id,out var later);
                    // A case alias is ambiguous in NuGet and is never published as add/remove.
                    if(prior is not null&&later is not null&&prior.PackageId!=later.PackageId)
                        return Incomplete();
                    if(prior is null)
                        changes.Add(new(left[i].Project,later!.PackageId,null,later.DeclaredVersion,"ADDED","NONE"));
                    else if(later is null)
                        changes.Add(new(left[i].Project,prior.PackageId,prior.DeclaredVersion,null,"REMOVED","NONE"));
                    else if(prior.DeclaredVersion!=later.DeclaredVersion)
                    {
                        if(!Version.TryParse(prior.DeclaredVersion,out var first)||
                            !Version.TryParse(later.DeclaredVersion,out var second)||first==second)
                            return Incomplete();
                        // Numeric stable versions, not lexicographic order or package compatibility.
                        var magnitude=first.Major!=second.Major?"MAJOR":
                            first.Minor!=second.Minor?"MINOR":"PATCH";
                        changes.Add(new(left[i].Project,prior.PackageId,prior.DeclaredVersion,later.DeclaredVersion,
                            first<second?"UPGRADED":"DOWNGRADED",magnitude));
                    }
                }
            }

            var ordered=Array.AsReadOnly(changes.ToArray());
            var status=ordered.Count==0?"NO_LITERAL_VERSION_CHANGES":"DECLARED_CHANGES_REVIEW_REQUIRED";
            var rollbackReference=ordered.Count==0?null:baselineCommit;
            // Bind both pinned inventories, exact ordered changes and interpretation.
            // A rollback reference names an old commit only; no rollback was performed.
            var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
                Schema,BaselineCommit=baselineCommit,CandidateCommit=candidateCommit,Status=status,
                BaselineInventorySha256=baseline.InventorySha256,CandidateInventorySha256=candidate.InventorySha256,
                RollbackReferenceCommit=rollbackReference,Changes=ordered,HumanReviewRequired=true,
                ResolvedGraphVerified=false,LicensesVerified=false,VulnerabilitiesVerified=false,
                CompatibilityVerified=false,RollbackTested=false,InstallationAuthorized=false,
                MergeAuthorized=false,DeploymentAuthorized=false,TradingAuthorized=false
            })));
            return new(baselineCommit,candidateCommit,status,true,baseline.InventorySha256,
                candidate.InventorySha256,digest,rollbackReference,ordered);
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or
            OperationCanceledException or ArgumentException)
        {
            // No partial result or untrusted error details.
            return Incomplete();
        }
    }

    private static bool Complete(MasterDeclaredDependencyInventory.Report report,string requested)=>
        report.CommitId==requested&&report.CommitVerified&&report.DeclaredInventoryComplete&&
        report.Status=="LITERAL_DECLARED_INVENTORY"&&report.InventorySha256 is not null;
}
