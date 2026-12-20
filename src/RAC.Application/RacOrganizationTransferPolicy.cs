namespace RAC.Application;

// Advisory graph proposal only; no persistent changes or permissions.
public static class RacOrganizationTransferPolicy
{
    public static IReadOnlyList<RacOrganization.Agent> Propose(
        IEnumerable<RacOrganization.Agent> agents, string memberId, string supervisorId)
    {
        ArgumentNullException.ThrowIfNull(agents);
        var snapshot = agents.ToArray();
        RacOrganizationHierarchy.Validate(snapshot);
        if (!snapshot.Any(x => x.Id == memberId) || !snapshot.Any(x => x.Id == supervisorId))
            throw new ArgumentException("Unknown member or supervisor.");
        var proposed = snapshot.Select(x => x.Id == memberId ? x with { ReportsTo = supervisorId } : x).ToArray();
        RacOrganizationHierarchy.Validate(proposed);
        return Array.AsReadOnly(proposed);
    }
}
