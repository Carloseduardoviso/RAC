namespace RAC.Application;

/// <summary>Checks a proposed reporting graph without persisting or activating it.</summary>
public static class RacOrganizationHierarchy
{
    public static void Validate(IEnumerable<RacOrganization.Agent> agents)
    {
        ArgumentNullException.ThrowIfNull(agents);
        var members = new Dictionary<string, RacOrganization.Agent>(StringComparer.OrdinalIgnoreCase);
        foreach (var agent in agents)
        {
            if (agent is null || !ValidId(agent.Id) ||
                string.IsNullOrWhiteSpace(agent.Name) || agent.Name.Length > 100 || agent.Name.Any(char.IsControl) ||
                string.IsNullOrWhiteSpace(agent.Role) || agent.Role.Length > 100 || agent.Role.Any(char.IsControl) ||
                (agent.ReportsTo is not null && !ValidId(agent.ReportsTo)))
                throw new ArgumentException("Invalid organization member.", nameof(agents));
            if (!members.TryAdd(agent.Id, agent))
                throw new ArgumentException("Duplicate organization member.", nameof(agents));
        }

        foreach (var leader in RacOrganization.Leaders)
            if (!members.TryGetValue(leader.Id, out var actual) ||
                actual.Id != leader.Id || actual.Role != leader.Role || actual.ReportsTo != leader.ReportsTo)
                throw new ArgumentException("Founding leadership must be preserved.", nameof(agents));

        // Iterative traversal, cached completed paths; no recursion depth limit.
        var complete = new HashSet<string>(StringComparer.Ordinal) { "ana" };
        foreach (var member in members.Values)
        {
            var path = new HashSet<string>(StringComparer.Ordinal);
            var current = member;
            while (!complete.Contains(current.Id))
            {
                if (!path.Add(current.Id))
                    throw new ArgumentException("Reporting cycle detected.", nameof(agents));
                if (current.ReportsTo is null ||
                    !members.TryGetValue(current.ReportsTo, out var supervisor) ||
                    supervisor.Id != current.ReportsTo)
                    throw new ArgumentException("Missing or invalid reporting supervisor.", nameof(agents));
                current = supervisor;
            }
            complete.UnionWith(path);
        }
    }

    private static bool ValidId(string? value) =>
        value is { Length: > 0 and <= 80 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
