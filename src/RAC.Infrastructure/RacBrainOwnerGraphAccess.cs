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
}
