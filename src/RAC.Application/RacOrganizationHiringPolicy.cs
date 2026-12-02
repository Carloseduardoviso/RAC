namespace RAC.Application;

// Pure proposal planning. No persistence, activation or trading authorization.
public static class RacOrganizationHiringPolicy
{
    public sealed record Recommendation(RacOrganizationFactory.Proposal Proposal,
        string Reason, bool RequiresResearchReview, bool RequiresRiskReview);

    public static IReadOnlyList<Recommendation> Plan(
        IEnumerable<RacOrganizationDemand.Gap> gaps, Guid evaluationId, int proposalBudget)
    {
        ArgumentNullException.ThrowIfNull(gaps);
        if(evaluationId==Guid.Empty) throw new ArgumentException("Invalid evaluation identity.",nameof(evaluationId));
        if(proposalBudget<0 || proposalBudget>1000) throw new ArgumentOutOfRangeException(nameof(proposalBudget));
        var rows=gaps.ToArray();
        if(rows.Any(x=>x.PendingTasks<0 || x.AvailableCapacity<0 || x.PendingAgents<0 || x.MissingAgents<=0 ||
            x.PendingTasks<=x.AvailableCapacity || x.MissingAgents>x.PendingTasks-x.AvailableCapacity))
            throw new ArgumentException("Invalid capacity gap.",nameof(gaps));
        var validated=rows.Select(x=>(Gap:x,Asset:RacOrganizationDemand.NormalizeAsset(x.Role,x.Asset))).ToArray();
        if(validated.GroupBy(x=>(x.Gap.Role,x.Asset)).Any(g=>g.Count()>1))
            throw new ArgumentException("Duplicate capacity gap.",nameof(gaps));
        foreach(var x in validated)
            RacOrganizationFactory.Create("virtual-validation","Validation",x.Gap.Role,x.Gap.Asset);
        var result=new List<Recommendation>();
        foreach(var x in validated.OrderByDescending(x=>x.Gap.MissingAgents)
            .ThenBy(x=>x.Gap.Role,StringComparer.Ordinal).ThenBy(x=>x.Asset,StringComparer.Ordinal))
        {
            for(long i=0;i<x.Gap.MissingAgents && result.Count<proposalBudget;i++)
            {
                var id="virtual-"+evaluationId.ToString("N")+"-"+result.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var proposal=RacOrganizationFactory.Create(id,"Specialist "+id,x.Gap.Role,x.Asset);
                result.Add(new(proposal,"CAPACITY_GAP",true,true));
            }
        }
        return result;
    }
}