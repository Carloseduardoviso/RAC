using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using RAC.Application;
using RAC.Infrastructure;
namespace RAC.Api.Security;

// Isolated rehearsal adapter. No HTTP route or trading authorization.
public sealed class IndependentResearchReviewer(IAuthorizationService authorization)
{
    public async Task<string> ValidateIdentityAsync(ClaimsPrincipal principal, IndependentResearchHumanApproval.Evidence approval)
    {
        var reviewer=principal.Identity?.Name;
        if(principal.Identity?.IsAuthenticated!=true || string.IsNullOrWhiteSpace(reviewer) || !string.Equals(reviewer,approval.Reviewer,StringComparison.Ordinal) || !(await authorization.AuthorizeAsync(principal,null,"RacRiskReviewer")).Succeeded)
            throw new InvalidOperationException("Research reviewer authorization required.");
        return reviewer;
    }
    public async Task<IndependentResearchHumanApproval.Receipt> ConsumeAsync(RacDbContext db,ClaimsPrincipal principal,IndependentResearchHumanApproval.Evidence approval,ResearchExperimentPlan.Row stress,string manifestId,TimeProvider clock,CancellationToken ct=default,IndependentResearchWindow? window=null)
    {
        var reviewer=await ValidateIdentityAsync(principal,approval);
        return await IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,reviewer,true,stress,manifestId,clock,ct,window);
    }
}
