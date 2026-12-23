using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Purpose-specific bridge for existing authenticated RacSession
/// owner endpoints. Internal readers independently recheck persisted
/// owner and session; this bridge is not an authentication service or grant.</summary>
public static class RacBrainOwnerGraphAccess
{
    public static Task<RacBrainSnapshot> ReadDepartmentAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal authenticatedOwner,string departmentId,int limit,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new RacBrainDepartmentGraphReader(factory).ReadAsync(authenticatedOwner,departmentId,limit,ct);
    }

    public sealed record RegistryReceipt(string OriginSha256,int MemberCount,DateTimeOffset ObservedUtc);
    public sealed record ReceiptComparison(string DepartmentId,string Status,RegistryReceipt Current,RegistryReceipt? Receipt,bool ReceiptChanged);

    public static Task<ReceiptComparison> CompareReceiptAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal authenticatedOwner,string departmentId,int limit,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new RacBrainDepartmentGraphReceiptStore(factory).CompareAsync(authenticatedOwner,departmentId,limit,false,ct);
    }

    public static Task<ReceiptComparison> CaptureReceiptAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal authenticatedOwner,string departmentId,int limit,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new RacBrainDepartmentGraphReceiptStore(factory).CompareAsync(authenticatedOwner,departmentId,limit,true,ct);
    }
    // Purpose-specific diagnostic bridge: no scope/rights grant, no raw source,
    // IDs, hashes or embeddings. Caller must use existing owner authentication.
    public sealed record KnowledgePreflight(string SourceKind,string RecordedReviewState,string LicenseMetadataState,
        IReadOnlyList<string> Blockers)
    {
        public bool ScopeVerified=>false;
        public bool LicenseVerified=>false;
        public bool ReviewerIdentityVerified=>false;
        public bool CanPersistEmbedding=>false;
        public bool CanRetrieve=>false;
        public bool TradingAuthorized=>false;
    }

    public static async Task<KnowledgePreflight> ReadKnowledgePreflightAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal authenticatedOwner,Guid memoryId,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var result=await new RacPersistedKnowledgePreflight(factory).InspectAsync(authenticatedOwner,memoryId,ct);
        return new(result.SourceKind,result.RecordedReviewState,result.LicenseMetadataState,result.Blockers);
    }
}
