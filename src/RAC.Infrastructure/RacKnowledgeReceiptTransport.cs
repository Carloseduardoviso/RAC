using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

/// <summary>Explicit inert receipt transport adapter. Not registered by the operational host.
/// Neither declarations nor local review receipts confer any source/retrieval authority.</summary>
public sealed class RacKnowledgeReceiptTransport(IDbContextFactory<RacDbContext> factory,TimeProvider clock)
{
    private readonly RacKnowledgeAuthorizationReceiptStore store=new(factory,clock);
    public sealed record Receipt(Guid Id,string Status);
    public sealed class ReceiptConflictException:Exception
    {
        internal ReceiptConflictException():base("Knowledge declaration is unavailable or conflicting.") { }
    }

    private static async Task<Receipt> ProjectAsync(Func<Task<RacKnowledgeAuthorizationReceiptStore.Receipt>> action)
    {
        try
        {
            var result=await action();
            return new(result.Id,result.Status);
        }
        catch(InvalidOperationException ex) when(RacKnowledgeAuthorizationReceiptStore.IsConflict(ex))
        {throw new ReceiptConflictException();}
    }

    public Task<Receipt> DeclareAsync(ClaimsPrincipal actor,Guid memory,Guid reviewer,string rights,string custody,
        DateTimeOffset expires,CancellationToken ct,Func<bool> permit)
    {
        ArgumentNullException.ThrowIfNull(permit);
        return ProjectAsync(()=>store.CreateAsync(actor,new(memory,reviewer,rights,custody,expires),ct,permit));
    }
    public Task<Receipt> InspectAsync(ClaimsPrincipal actor,Guid id,Guid memory,CancellationToken ct,Func<bool> permit)
    {
        ArgumentNullException.ThrowIfNull(permit);
        return ProjectAsync(()=>store.InspectAsync(actor,id,memory,ct,permit));
    }
    public Task<Receipt> ReviewAsync(ClaimsPrincipal actor,Guid id,Guid memory,string rights,string custody,bool approved,
        CancellationToken ct,Func<bool> permit)
    {
        ArgumentNullException.ThrowIfNull(permit);
        return ProjectAsync(()=>store.ReviewAsync(actor,new(id,memory,rights,custody,approved),ct,permit));
    }
    public Task<Receipt> RevokeAsync(ClaimsPrincipal actor,Guid id,Guid memory,CancellationToken ct,Func<bool> permit)
    {
        ArgumentNullException.ThrowIfNull(permit);
        return ProjectAsync(()=>store.RevokeAsync(actor,id,memory,ct,permit));
    }
}
