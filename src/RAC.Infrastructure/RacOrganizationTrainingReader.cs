using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Read-only training planning and assessment of declarations against actual
// organization membership. No proof of training completion or executor activation.
public sealed class RacOrganizationTrainingReader(IDbContextFactory<RacDbContext> factory,TimeProvider clock)
{
    private const int MaxMembers=10000;
    public sealed record MemberPlan(string MemberState,RacOrganizationTrainingPolicy.Plan Plan);
    public sealed record MemberAssessment(MemberPlan Member,RacOrganizationTrainingPolicy.Assessment Assessment);
    public async Task<IReadOnlyList<MemberPlan>> ReadPlansAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        var members=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).Take(MaxMembers+1).ToListAsync(ct);
        if(members.Count>MaxMembers)throw new InvalidOperationException("Training plan snapshot capacity exceeded.");
        RacOrganizationHierarchy.Validate(members.Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)));
        return Array.AsReadOnly(members.Select(x=>new MemberPlan(x.State,RacOrganizationTrainingPolicy.Create(x.Id,x.Role))).ToArray());
    }

    public async Task<MemberAssessment> AssessAsync(string memberId,IReadOnlyList<RacOrganizationTrainingPolicy.Observation> observations,CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        await using var db=await factory.CreateDbContextAsync(ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null||member.Id!=memberId)throw new InvalidOperationException("Unknown member.");
        var plan=RacOrganizationTrainingPolicy.Create(member.Id,member.Role);
        return new(new MemberPlan(member.State,plan),RacOrganizationTrainingPolicy.Assess(plan,observations,clock.GetUtcNow()));
    }
}
