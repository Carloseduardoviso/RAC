using System.Security.Cryptography;
using System.Text.Json;
using Impact=RAC.MasterCli.MasterProjectGraphImpact.Report;

namespace RAC.MasterCli;

/// <summary>Maps existing documentary code/test references to containing projects.
/// Files outside the literal project graph remain explicitly unmapped, not missing.</summary>
public static class MasterRequirementProjectMap
{
    public sealed record Reference(string Id,IReadOnlyList<string> CodePaths,IReadOnlyList<string> TestPaths);
    public sealed record Requirement(string Id,IReadOnlyList<string> CodePaths,IReadOnlyList<string> TestPaths,
        IReadOnlyList<string> CodeProjects,IReadOnlyList<string> TestProjects,
        IReadOnlyList<string> UnmappedCodePaths,IReadOnlyList<string> UnmappedTestPaths,
        IReadOnlyList<string> CodeProjectDependencies)
    {
        public bool BehaviorVerified=>false;
    }
    public sealed record ProjectGroup(string Project,IReadOnlyList<string> CodeRequirementIds,
        IReadOnlyList<string> TestRequirementIds);
    public sealed record Report(string CommitId,string Status,bool AnalysisComplete,string? GraphSha256,
        string? EvidenceSha256,IReadOnlyList<Requirement> Requirements,IReadOnlyList<ProjectGroup> ProjectGroups)
    {
        public int TotalRequirements=>Requirements.Count;
        public int WithCodeProject=>Requirements.Count(x=>x.CodeProjects.Count>0);
        public int WithTestProject=>Requirements.Count(x=>x.TestProjects.Count>0);
        public int AllCodePathsMapped=>Requirements.Count(x=>x.CodePaths.Count>0&&x.UnmappedCodePaths.Count==0);
        public int AllTestPathsMapped=>Requirements.Count(x=>x.TestPaths.Count>0&&x.UnmappedTestPaths.Count==0);
        public string ReferenceOrigin=>"CURRENT_CHECKOUT_DOCUMENTARY_MAPPING";
        public bool ReferenceCommitVerified=>false;
        public bool HomologationVerified=>false;
        public bool RuntimeImpactVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=3||args[0]!="mapa-projetos-requisitos"||args[1]!="--commit")
            throw new ArgumentException("Use mapa-projetos-requisitos --commit <sha40>.");
        var impact=MasterProjectGraphImpact.Analyze(MasterProjectGraph.Query(root,args[2]));
        var backlog=MasterGapBacklog.Analyze(root);
        if(backlog.total!=backlog.requisitos.Length)throw new InvalidDataException("Backlog inconsistente.");
        return Analyze(backlog.requisitos.Select(x=>new Reference(x.id,x.codigo,x.testes)).ToArray(),impact);
    }

    public static Report Analyze(IReadOnlyList<Reference> references,Impact impact)
    {
        ArgumentNullException.ThrowIfNull(references);
        ArgumentNullException.ThrowIfNull(impact);
        if(references.Count is <1 or >10_000||
           references.Any(x=>x is null||string.IsNullOrWhiteSpace(x.Id)||x.CodePaths is null||x.TestPaths is null||
            x.CodePaths.Count>1000||x.TestPaths.Count>1000||
            x.CodePaths.Concat(x.TestPaths).Any(string.IsNullOrWhiteSpace))||
           references.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=references.Count)
            throw new ArgumentException("Invalid or duplicate documentary requirement reference.");
        if(!impact.AnalysisComplete||impact.GraphSha256 is null||impact.EvidenceSha256 is null)
            return new(impact.CommitId,"INCOMPLETE_GRAPH",false,null,null,[],[]);

        var rows=new List<Requirement>();
        foreach(var reference in references.OrderBy(x=>x.Id,StringComparer.Ordinal))
        {
            var code=Sorted(reference.CodePaths);
            var tests=Sorted(reference.TestPaths);
            var codeLinks=code.Select(p=>(Path:p,Project:MasterCapabilityDependencyMap.ResolveProject(impact.Projects,p))).ToArray();
            var testLinks=tests.Select(p=>(Path:p,Project:MasterCapabilityDependencyMap.ResolveProject(impact.Projects,p))).ToArray();
            var codeProjects=Sorted(codeLinks.Where(x=>x.Project is not null).Select(x=>x.Project!.Project));
            var testProjects=Sorted(testLinks.Where(x=>x.Project is not null).Select(x=>x.Project!.Project));
            var dependencies=Sorted(codeLinks.Where(x=>x.Project is not null).SelectMany(x=>
                x.Project!.DirectDependencies.Concat(x.Project.IndirectDependencies)));
            rows.Add(new(reference.Id,code,tests,codeProjects,testProjects,
                Sorted(codeLinks.Where(x=>x.Project is null).Select(x=>x.Path)),
                Sorted(testLinks.Where(x=>x.Project is null).Select(x=>x.Path)),dependencies));
        }

        var groups=Sorted(rows.SelectMany(x=>x.CodeProjects.Concat(x.TestProjects))).Select(project=>
            new ProjectGroup(project,Sorted(rows.Where(x=>x.CodeProjects.Contains(project,StringComparer.Ordinal)).Select(x=>x.Id)),
                Sorted(rows.Where(x=>x.TestProjects.Contains(project,StringComparer.Ordinal)).Select(x=>x.Id)))).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_REQUIREMENT_PROJECT_MAP_V1",impact.CommitId,impact.GraphSha256,
            ImpactSha256=impact.EvidenceSha256,Requirements=rows,ProjectGroups=groups
        })));
        return new(impact.CommitId,"DOCUMENTARY_PROJECT_MAP",true,impact.GraphSha256,digest,rows.AsReadOnly(),Array.AsReadOnly(groups));
    }

    private static IReadOnlyList<string> Sorted(IEnumerable<string> values)=>
        Array.AsReadOnly(values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
}
