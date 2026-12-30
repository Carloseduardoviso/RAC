using System.IO.Compression;
using System.Security.Cryptography;
using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportPackageVerificationTests
{
    private static RacSyntheticExecutiveReportPackage.Export Build()=>RacSyntheticExecutiveReportDemo.Build();
    private static RacSyntheticExecutiveReportPackage.Verification Verify(byte[]? bytes,string evidence)=>
        RacSyntheticExecutiveReportPackage.Verify(bytes,"PAPER_DEMO","demo-executive",evidence);
    [Fact]
    public void Generated_package_is_verified_at_build_and_matches_exact_zip_digest()
    {
        var built=Build();Assert.NotNull(built.Zip);
        Assert.True(built.VerifiedAtBuild);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(built.Zip)),built.PackageSha256);
        var r=Verify(built.Zip,built.EvidenceSha256);
        Assert.True(r.MatchesDeclaredInventory);
        Assert.Equal(4,r.FilesVerified);
        Assert.Equal(built.PackageSha256,r.PackageSha256);
        Assert.False(r.IndependentAuthenticityVerified);
        Assert.False(r.RealDataVerified);
    }
    [Fact]
    public void Correct_bytes_with_wrong_expected_evidence_or_scope_do_not_verify()
    {
        var built=Build();
        Assert.False(Verify(built.Zip,new string('A',64)).MatchesDeclaredInventory);
        Assert.False(RacSyntheticExecutiveReportPackage.Verify(built.Zip,"TRAINING_DEMO","demo-executive",built.EvidenceSha256).MatchesDeclaredInventory);
    }
    [Fact]
    public void Changed_report_bytes_fail_declared_inventory_check()
    {
        var built=Build();
        using var buffer=new MemoryStream();
        buffer.Write(built.Zip!);buffer.Position=0;
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Update,leaveOpen:true))
        {
            using var stream=zip.GetEntry("executive-series-demo.csv")!.Open();
            stream.Seek(0,SeekOrigin.End);
            stream.WriteByte(10);
        }
        var result=Verify(buffer.ToArray(),built.EvidenceSha256);
        Assert.False(result.MatchesDeclaredInventory);
        Assert.Null(result.PackageSha256);
    }
    [Fact]
    public void Truncated_and_absent_bytes_do_not_verify()
    {
        var built=Build();
        Assert.False(Verify(built.Zip![..20],built.EvidenceSha256).MatchesDeclaredInventory);
        Assert.False(Verify(null,built.EvidenceSha256).MatchesDeclaredInventory);
    }
    [Fact]
    public void Incomplete_previews_never_claim_verified_package()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Weekly,1,[Category.Costs]));
        Assert.Null(preview.Package.Zip);
        Assert.Null(preview.Package.PackageSha256);
        Assert.False(preview.Package.VerifiedAtBuild);
    }
}
