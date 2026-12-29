using RAC.Application;
using static RAC.Application.RacSyntheticModelMetadataComparison;
namespace RAC.Tests;
public sealed class RacSyntheticModelMetadataComparisonTests
{
    private static readonly Candidate A=new("demo-alpha",1,"demo-license-a",new string('A',64),4096,2048);
    private static readonly Candidate B=new("demo-beta",2,"demo-license-b",new string('B',64),8192,null);
    private static Report Run(params Candidate[] rows)=>Compare("SYNTHETIC_ONLY",rows);
    [Fact]
    public void Declared_values_are_preserved_without_recommending_or_selecting_models()
    {
        var r=Run(B,A);Assert.Equal(new[]{"demo-alpha","demo-beta"},r.Rows.Select(x=>x.Id));
        Assert.Equal(4096L,r.Rows[0].DeclaredRamMiB);Assert.Equal(8192L,r.Rows[1].DeclaredRamMiB);
        Assert.Equal(2,r.LicenseReferences);Assert.Equal(2,r.RamDeclarations);Assert.Equal(1,r.VramDeclarations);
        Assert.False(r.LicenseVerified);Assert.False(r.ModelExecuted);Assert.False(r.SelectionAuthorized);
    }
    [Fact]
    public void Missing_metadata_is_not_converted_to_zero_or_license_verified()
    {
        var r=Run(A with{LicenseId=null,LicenseSha256=null,DeclaredRamMiB=null,DeclaredVramMiB=null});
        Assert.Equal(0,r.LicenseReferences);Assert.Equal(0,r.RamDeclarations);Assert.Equal(0,r.VramDeclarations);
        Assert.Null(r.Rows[0].DeclaredRamMiB);Assert.False(r.LicenseVerified);
    }
    [Fact]
    public void Distinct_versions_are_preserved_without_collapsing_identity()
    {
        var r=Run(A with{Version=2},A);Assert.Equal(new[]{1,2},r.Rows.Select(x=>x.Version));
    }
    [Fact]
    public void Digest_is_order_independent_and_binds_declared_license()
    {
        Assert.Equal(Run(A,B).EvidenceSha256,Run(B,A).EvidenceSha256);
        Assert.NotEqual(Run(A,B).EvidenceSha256,Run(A,B with{LicenseSha256=new string('C',64)}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_live_mode_duplicate_identity_and_invalid_metadata()
    {
        Assert.Throws<ArgumentException>(()=>Compare("LIVE",[A]));
        Assert.Throws<ArgumentException>(()=>Run(A,A));
        Assert.Throws<ArgumentException>(()=>Run(A with{Id="real-model"}));
        Assert.Throws<ArgumentException>(()=>Run(A with{LicenseSha256=null}));
        Assert.Throws<ArgumentException>(()=>Run(A with{DeclaredRamMiB=0}));
        Assert.Throws<ArgumentException>(()=>Run(A with{DeclaredVramMiB=-1}));
        Assert.Throws<ArgumentException>(()=>Run(A with{Version=0}));
    }
}
