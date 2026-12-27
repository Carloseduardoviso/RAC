using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace RAC.Infrastructure;

// Only admission of NEW work. Do not use for claim, renewal, completion,
// or recovery: draining must allow existing work to reach a terminal state.
internal static class RacOrganizationTaskAdmission
{
    internal static async Task<bool> AllowsNewAsync(RacDbContext db,string leader,string specialist,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable task admission transaction is required.");
        if(leader==specialist) return false;
        // Read the authoritative rows before insertion, under the same
        // serializable transaction. Compare CLR strings, not SQL's
        // case-insensitive and trailing-space-insensitive equality.
        var members=await db.OrganizationMembers.AsNoTracking()
            .Where(x=>x.Id==leader||x.Id==specialist)
            .Select(x=>new{x.Id,x.State}).Take(3).ToArrayAsync(ct);
        return members.Length==2&&
            members.Count(x=>x.Id==leader&&x.State is ("REGISTERED" or "ACTIVE"))==1&&
            members.Count(x=>x.Id==specialist&&x.State is ("REGISTERED" or "ACTIVE"))==1;
    }
}
