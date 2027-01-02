using RAC.Application;
using Audit=RAC.Application.RacSyntheticDeliveryReceiptAudit;
using Review=RAC.Application.RacSyntheticExecutivePackageReceiptReview;

namespace RAC.Tests;

public sealed class RacSyntheticExecutivePackageReceiptReviewTests
{
    private static readonly DateTimeOffset At=new(2027,1,1,12,0,0,TimeSpan.Zero);
    private static readonly RacSyntheticExecutiveReportPackage.Export Package=
        RacSyntheticExecutiveReportDemo.Build();
    private static Audit.Expected Expected=>new("demo-executive-report","demo-document-channel",
        At.AddMinutes(-20),Package.PackageSha256!);
    private static Audit.Receipt Receipt=>new(Expected.ReportId,Expected.ChannelId,
        "RECORDED_DECLARATION",At.AddMinutes(-10),Expected.Digest);

    private static Review.Result Inspect(byte[]? bytes,Audit.Expected expected,
        IReadOnlyList<Audit.Receipt> receipts,string? evidence=null,string mode="SYNTHETIC_ONLY")=>
        Review.Inspect(mode,At,"PAPER_DEMO","demo-executive",evidence??Package.EvidenceSha256,
            bytes,expected,receipts);

    private static void NoAuthority(Review.Result result)
    {
        Assert.False(result.IndependentAuthenticityVerified);
        Assert.False(result.DeliveryVerified);
        Assert.False(result.MessageSent);
        Assert.False(result.RetryScheduled);
        Assert.False(result.ExternalActionAuthorized);
    }

    [Fact]
    public void Exact_package_bytes_bind_one_declared_receipt_without_claiming_delivery()
    {
        var result=Inspect(Package.Zip,Expected,[Receipt]);
        Assert.Equal("DECLARED_PACKAGE_BOUND",result.PackageStatus);
        Assert.Equal(Package.PackageSha256,result.PackageSha256);
        Assert.NotNull(result.ReceiptAudit);
        Assert.Equal(1,result.ReceiptAudit.MatchingDeclarations);
        Assert.False(result.ReceiptAudit.DeliveryVerified);
        NoAuthority(result);
    }

    [Fact]
    public void Missing_receipt_remains_missing_for_verified_package()
    {
        var result=Inspect(Package.Zip,Expected,[]);
        Assert.Equal("DECLARED_PACKAGE_BOUND",result.PackageStatus);
        Assert.NotNull(result.ReceiptAudit);
        Assert.Equal(1,result.ReceiptAudit.ExpectedCount);
        Assert.Equal(1,result.ReceiptAudit.MissingCount);
        Assert.Equal(0,result.ReceiptAudit.MatchingDeclarations);
        NoAuthority(result);
    }

    [Fact]
    public void Evidence_digest_is_not_a_package_receipt_digest()
    {
        Assert.NotEqual(Package.EvidenceSha256,Expected.Digest);
        var result=Inspect(Package.Zip,Expected,[Receipt with{Digest=Package.EvidenceSha256}]);
        Assert.Equal("DECLARED_PACKAGE_BOUND",result.PackageStatus);
        Assert.NotNull(result.ReceiptAudit);
        Assert.Equal(0,result.ReceiptAudit.MatchingDeclarations);
        Assert.Contains("DIGEST_MISMATCH:demo-executive-report",result.ReceiptAudit.Findings);
        NoAuthority(result);
    }

    [Fact]
    public void Matching_receipt_cannot_rescue_mismatched_expected_zip_digest()
    {
        var expected=Expected with{Digest=Package.EvidenceSha256};
        var result=Inspect(Package.Zip,expected,[Receipt with{Digest=expected.Digest}]);
        Assert.Equal("DECLARED_PACKAGE_DIGEST_MISMATCH",result.PackageStatus);
        Assert.Null(result.PackageSha256);
        Assert.Null(result.ReceiptAudit);
        NoAuthority(result);
    }

    [Fact]
    public void Missing_truncated_and_wrong_scope_packages_never_generate_receipt_audit()
    {
        var missing=Inspect(null,Expected,[Receipt]);
        Assert.Equal("PACKAGE_UNAVAILABLE",missing.PackageStatus);
        var truncated=Inspect(Package.Zip![..20],Expected,[Receipt]);
        Assert.Equal("INVALID_DECLARED_PACKAGE",truncated.PackageStatus);
        var scope=Inspect(Package.Zip,Expected,[Receipt],evidence:new string('A',64));
        Assert.Equal("DECLARED_SCOPE_MISMATCH",scope.PackageStatus);
        foreach(var result in new[]{missing,truncated,scope})
        {
            Assert.Null(result.PackageSha256);
            Assert.Null(result.ReceiptAudit);
            NoAuthority(result);
        }
    }

    [Fact]
    public void Invalid_declared_scope_and_duplicate_receipts_are_rejected_even_without_package()
    {
        Assert.Throws<ArgumentException>(()=>Inspect(null,Expected,[],mode:"LIVE"));
        Assert.Throws<ArgumentException>(()=>Inspect(null,Expected,[Receipt,Receipt]));
    }
}
