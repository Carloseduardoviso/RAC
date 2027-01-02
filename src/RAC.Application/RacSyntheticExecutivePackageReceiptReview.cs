using Audit=RAC.Application.RacSyntheticDeliveryReceiptAudit;
using Package=RAC.Application.RacSyntheticExecutiveReportPackage;

namespace RAC.Application;

/// <summary>Links a local fictional package's verified inventory and exact
/// ZIP digest to a separate receipt declaration. Never verifies delivery,
/// provenance, an external recipient, or permission to act.</summary>
public static class RacSyntheticExecutivePackageReceiptReview
{
    public sealed record Result(string PackageStatus,string? PackageSha256,Audit.Report? ReceiptAudit)
    {
        public bool IndependentAuthenticityVerified=>false;
        public bool DeliveryVerified=>false;
        public bool MessageSent=>false;
        public bool RetryScheduled=>false;
        public bool ExternalActionAuthorized=>false;
    }

    public static Result Inspect(string mode,DateTimeOffset asOf,string expectedEnvironment,
        string expectedPortfolio,string expectedEvidence,byte[]? archive,Audit.Expected expected,
        IReadOnlyList<Audit.Receipt> receipts)
    {
        // Validate bounded fictional declarations even if the package is unavailable.
        // The local audit is exposed only after the exact declared ZIP bytes match.
        var declaredAudit=Audit.Inspect(mode,asOf,[expected],receipts);
        var verification=Package.Verify(archive,expectedEnvironment,expectedPortfolio,expectedEvidence);
        if(!verification.MatchesDeclaredInventory)
            return new(verification.Status,null,null);
        if(verification.PackageSha256!=expected.Digest)
            return new("DECLARED_PACKAGE_DIGEST_MISMATCH",null,null);
        return new("DECLARED_PACKAGE_BOUND",verification.PackageSha256,declaredAudit);
    }
}
