using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Historical review of fictional manually recorded work and tool references.
/// No assignment, matching of candidates, authorization, delegation, installation or execution.</summary>
public static class RacSyntheticWorkRecordReview
{
    public sealed record Record(string Id,string ProjectId,string PersonRef,string RequiredSkill,string? DeclaredSkill,
        string ToolRef,int ToolVersion,DateOnly RecordedOn);
    public sealed record ProjectRow(string ProjectId,int RecordCount,int MatchingSkillDeclarations,
        int DifferentSkillDeclarations,int MissingSkillDeclarations);
    public sealed record ToolVersionRow(string ToolRef,int Version,int RecordCount,int DistinctProjects);
    public sealed record Report(IReadOnlyList<ProjectRow> Projects,IReadOnlyList<ToolVersionRow> ToolVersions,
        string EvidenceSha256)
    {
        public bool AssignmentPerformed=>false;
        public bool ToolUseAuthorized=>false;
        public bool AccessAuthorized=>false;
        public bool IsolationVerified=>false;
        public bool CompetenceVerified=>false;
        public bool RevocationExecuted=>false;
    }
    public static Report Summarize(string mode,DateOnly asOf,IReadOnlyList<Record> records)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||records is null||records.Count>1000)
            throw new ArgumentException("Bounded fictional manual records required.");
        var rows=records.ToArray();
        if(rows.Any(x=>x is null||!Demo(x.Id)||!Demo(x.ProjectId)||!Demo(x.PersonRef)||
            !Demo(x.RequiredSkill)||(x.DeclaredSkill is not null&&!Demo(x.DeclaredSkill))||!Demo(x.ToolRef)||
            x.ToolVersion is <1 or >1000000||x.RecordedOn==default||x.RecordedOn>asOf)||
            rows.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate record declaration.");
        rows=rows.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        var projects=rows.GroupBy(x=>x.ProjectId,StringComparer.Ordinal).OrderBy(x=>x.Key,StringComparer.Ordinal)
            .Select(g=>new ProjectRow(g.Key,g.Count(),g.Count(x=>x.DeclaredSkill==x.RequiredSkill),
                g.Count(x=>x.DeclaredSkill is not null&&x.DeclaredSkill!=x.RequiredSkill),
                g.Count(x=>x.DeclaredSkill is null))).ToArray();
        var tools=rows.GroupBy(x=>(x.ToolRef,x.ToolVersion)).OrderBy(g=>g.Key.ToolRef,StringComparer.Ordinal)
            .ThenBy(g=>g.Key.ToolVersion).Select(g=>new ToolVersionRow(g.Key.ToolRef,g.Key.ToolVersion,g.Count(),
                g.Select(x=>x.ProjectId).Distinct(StringComparer.Ordinal).Count())).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_WORK_RECORD_REVIEW_V1",AsOf=asOf,Records=rows})));
        return new(Array.AsReadOnly(projects),Array.AsReadOnly(tools),digest);
    }
    private static bool Demo(string? x)=>x is {Length:>5 and <=80}&&x.StartsWith("demo-",StringComparison.Ordinal)&&
        x.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
