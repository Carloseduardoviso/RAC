using RAC.Application;
using Xunit;

public class RacOrganizationHierarchyTests
{
    [Fact]
    public void EveryInitialAgentReachesCoordinatorWithoutCycles()
    {
        var agents = RacOrganization.All.ToDictionary(x => x.Id);
        foreach (var agent in agents.Values)
        {
            var visited = new HashSet<string>();
            var current = agent;
            while (current.ReportsTo is not null)
            {
                Assert.True(visited.Add(current.Id), "Reporting cycle detected");
                Assert.True(agents.ContainsKey(current.ReportsTo), "Missing supervisor");
                current = agents[current.ReportsTo];
            }
            Assert.Equal("ana", current.Id);
        }
    }
}
