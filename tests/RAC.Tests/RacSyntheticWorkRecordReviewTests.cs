using Review=RAC.Application.RacSyntheticWorkRecordReview;
namespace RAC.Tests;
public sealed class RacSyntheticWorkRecordReviewTests
{
    private static readonly DateOnly Day=new(2026,12,20);
    private static Review.Record Record(string id,string project,string person,string required,string? declared,
        string tool,int version)=>new(id,project,person,required,declared,tool,version,Day.AddDays(-1));
    private static readonly Review.Record A=Record("demo-a","demo-project-a","demo-person-a","demo-skill-a",
        "demo-skill-a","demo-tool",1);
    private static readonly Review.Record B=Record("demo-b","demo-project-b","demo-person-b","demo-skill-b",
        null,"demo-tool",2);
    private static Review.Report Run(params Review.Record[] rows)=>Review.Summarize("SYNTHETIC_ONLY",Day,rows);

    [Fact]
    public void Manual_work_records_group_by_project_and_preserve_missing_skill_metadata()
    {
        var r=Run(A,B);
        Assert.Equal(2,r.Projects.Count);
        Assert.Equal(1,r.Projects[0].MatchingSkillDeclarations);
        Assert.Equal(1,r.Projects[1].MissingSkillDeclarations);
        Assert.False(r.AssignmentPerformed);
        Assert.False(r.ToolUseAuthorized);
        Assert.False(r.AccessAuthorized);
    }

    [Fact]
    public void Tool_versions_and_counted_project_references_remain_separate()
    {
        var r=Run(A,B,A with{Id="demo-c",ProjectId=B.ProjectId});
        Assert.Equal(2,r.ToolVersions.Count);
        Assert.Equal(1,r.ToolVersions[0].Version);
        Assert.Equal(2,r.ToolVersions[0].RecordCount);
        Assert.Equal(2,r.ToolVersions[0].DistinctProjects);
        Assert.Equal(1,r.ToolVersions[1].RecordCount);
        Assert.False(r.IsolationVerified);
    }

    [Fact]
    public void Mismatched_declaration_is_visible_without_assigning_anyone_else()
    {
        var r=Run(A with{DeclaredSkill="demo-other-skill"});
        Assert.Equal(1,Assert.Single(r.Projects).DifferentSkillDeclarations);
        Assert.False(r.AssignmentPerformed);
    }

    [Fact]
    public void Rejects_nonfictional_or_duplicate_records_and_future_dates()
    {
        Assert.Throws<ArgumentException>(()=>Run(A,A));
        Assert.Throws<ArgumentException>(()=>Run(A with{PersonRef="real-person"}));
        Assert.Throws<ArgumentException>(()=>Run(A with{ToolVersion=0}));
        Assert.Throws<ArgumentException>(()=>Run(A with{RecordedOn=Day.AddDays(1)}));
        Assert.Throws<ArgumentException>(()=>Review.Summarize("LIVE",Day,[A]));
    }

    [Fact]
    public void Canonical_hash_binds_exact_manual_references_without_order_dependence()
    {
        Assert.Equal(Run(A,B).EvidenceSha256,Run(B,A).EvidenceSha256);
        Assert.NotEqual(Run(A,B).EvidenceSha256,Run(A,B with{DeclaredSkill="demo-skill-b"}).EvidenceSha256);
    }
}
