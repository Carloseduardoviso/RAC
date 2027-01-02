using RAC.Application;
using Audit=RAC.Application.RacSyntheticDeliveryReceiptAudit;
using Demo=RAC.Application.RacSyntheticExecutiveReportDemo;
using Preferences=RAC.Application.RacSyntheticExecutiveReportPreferences;
using Review=RAC.Application.RacSyntheticExecutivePackageReceiptReview;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportDemoReceiptTests
{
    private static readonly DateTimeOffset At=new(2028,3,20,12,0,0,TimeSpan.Zero);
    private static readonly Preferences.Selection Selected=new(Cadence.Monthly,1,[Category.Costs]);
    private static readonly RacSyntheticExecutiveReportPackage.Export Exported=Demo.Preview(Selected).Package;
    private static Audit.Expected Declaration=>new("demo-monthly-costs","demo-local-review",
        At.AddMinutes(-20),Exported.PackageSha256!);
    private static Audit.Receipt Receipt=>new(Declaration.ReportId,Declaration.ChannelId,
        "RECORDED_DECLARATION",At.AddMinutes(-10),Declaration.Digest);

    private static Review.Result ReviewSelection(Preferences.Selection selection,
        IReadOnlyList<Audit.Receipt> receipts)=>Demo.ReviewDeclaredPackageReceipt(selection,At,Declaration,receipts);

    private static void NoAuthority(Review.Result result)
    {
        Assert.False(result.IndependentAuthenticityVerified);
        Assert.False(result.DeliveryVerified);
        Assert.False(result.MessageSent);
        Assert.False(result.RetryScheduled);
        Assert.False(result.ExternalActionAuthorized);
    }

    [Fact]
    public void Explicit_receipt_declaration_matches_actual_selected_demo_package()
    {
        Assert.NotNull(Exported.Zip);
        Assert.True(Exported.VerifiedAtBuild);
        var result=ReviewSelection(Selected,[Receipt]);
        Assert.Equal("DECLARED_PACKAGE_BOUND",result.PackageStatus);
        Assert.Equal(Exported.PackageSha256,result.PackageSha256);
        Assert.NotNull(result.ReceiptAudit);
        Assert.Equal(1,result.ReceiptAudit.MatchingDeclarations);
        Assert.False(result.ReceiptAudit.DeliveryVerified);
        NoAuthority(result);
    }

    [Fact]
    public void Exporting_a_demo_package_does_not_fabricate_missing_receipt()
    {
        var result=ReviewSelection(Selected,[]);
        Assert.Equal("DECLARED_PACKAGE_BOUND",result.PackageStatus);
        Assert.NotNull(result.ReceiptAudit);
        Assert.Equal(1,result.ReceiptAudit.MissingCount);
        Assert.Equal(0,result.ReceiptAudit.MatchingDeclarations);
        NoAuthority(result);
    }

    [Fact]
    public void Receipt_for_another_exported_selection_cannot_reconcile()
    {
        Preferences.Selection different=new(Cadence.Monthly,2,[Category.Costs]);
        var other=Demo.Preview(different).Package;
        Assert.NotNull(other.Zip);
        Assert.NotEqual(Exported.PackageSha256,other.PackageSha256);
        var result=ReviewSelection(different,[Receipt]);
        Assert.Equal("DECLARED_PACKAGE_DIGEST_MISMATCH",result.PackageStatus);
        Assert.Null(result.PackageSha256);
        Assert.Null(result.ReceiptAudit);
        NoAuthority(result);
    }

    [Fact]
    public void Unavailable_weekly_selection_never_reconciles_declared_receipt()
    {
        var result=ReviewSelection(new(Cadence.Weekly,1,[Category.Costs]),[Receipt]);
        Assert.Equal("PACKAGE_UNAVAILABLE",result.PackageStatus);
        Assert.Null(result.PackageSha256);
        Assert.Null(result.ReceiptAudit);
        NoAuthority(result);
    }
}
