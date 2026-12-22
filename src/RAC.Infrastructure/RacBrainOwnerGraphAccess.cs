using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Purpose-specific bridge for the existing authenticated RacSession
/// owner endpoint. The internal reader independently rechecks the persisted
/// owner and session. This bridge is not an authentication service or grant.</summary>
public static class RacBrainOwnerGraphAccess
{
    public static Task<RacBrainSnapshot> ReadDepartmentAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal authenticatedOwner,string departmentId,int limit,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new RacBrainDepartmentGraphReader(factory).ReadAsync(authenticatedOwner,departmentId,limit,ct);
    }
}
