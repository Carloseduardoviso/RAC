using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationSuccessionBoundaryTests
{
    private static RacOrganization.Agent Member(string id, string supervisor, string role = "AUDIT") =>
        new(id, "Synthetic fixture", role, supervisor);

    private static RacOrganization.Agent[] Graph(string outgoingSupervisor = "carlos",
        string successorSupervisor = "fixture-anchor") => RacOrganization.Leaders.Concat(new[]
    {
        Member("fixture-anchor", "carlos"),
        Member("fixture-old", outgoingSupervisor),
        Member("fixture-new", successorSupervisor),
        Member("fixture-child-z", "fixture-old"),
        Member("fixture-child-a", "fixture-old"),
        Member("fixture-grandchild", "fixture-child-z"),
        Member("fixture-unrelated", "rebeca")
    }).ToArray();

    private static void NoAuthority(RacOrganizationSuccessionPolicy.ReassignmentPreview result)
    {
        Assert.False(result.TransferAuthorized);
        Assert.False(result.ActivationAuthorized);
        Assert.False(result.DeactivationAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.MemoryContinuityVerified);
        Assert.False(result.SuccessorHomologated);
    }

    [Fact]
    public void SameFoundingScopePermitsOnlyExactOrderedDirectReportPreviewWithoutMutatingGraph()
    {
        var graph = Graph();
        var frozen = graph.ToArray();
        var result = RacOrganizationSuccessionPolicy.PreviewReassignments(graph, "fixture-old", "fixture-new");
        Assert.True(result.FoundingScopePreserved);
        Assert.Equal("SUCCESSION_SCOPE_PRESERVED", result.Reason);
        Assert.Equal(new[] { "fixture-child-a", "fixture-child-z" }, result.Reassignments.Select(x => x.MemberId));
        Assert.All(result.Reassignments, x =>
        {
            Assert.Equal("fixture-old", x.PreviousSupervisorId);
            Assert.Equal("fixture-new", x.ProposedSupervisorId);
        });
        Assert.Equal(frozen, graph);
        Assert.DoesNotContain(result.Reassignments, x => x.MemberId is "fixture-grandchild" or "fixture-unrelated" or "carlos");
        NoAuthority(result);
        var reordered = RacOrganizationSuccessionPolicy.PreviewReassignments(graph.Reverse(), "fixture-old", "fixture-new");
        Assert.Equal(result.Reassignments, reordered.Reassignments);
    }

    [Theory]
    [InlineData("carlos", "rebeca")]
    [InlineData("rebeca", "carlos")]
    [InlineData("carlos", "ana")]
    [InlineData("ana", "rebeca")]
    [InlineData("rebeca", "fixture-anchor")]
    public void SameRoleDoesNotPermitCrossFoundingSupervisorReassignment(string outgoingSupervisor, string successorSupervisor)
    {
        var graph = Graph(outgoingSupervisor, successorSupervisor);
        var result = RacOrganizationSuccessionPolicy.PreviewReassignments(graph, "fixture-old", "fixture-new");
        Assert.False(result.FoundingScopePreserved);
        Assert.Equal("SUCCESSION_SUPERVISOR_SCOPE_MISMATCH", result.Reason);
        Assert.Empty(result.Reassignments);
        Assert.Equal("fixture-old", graph.Single(x => x.Id == "fixture-child-a").ReportsTo);
        NoAuthority(result);
    }

    [Fact]
    public void CrossFoundingScopeAlsoDeniesPreviewWithoutDirectReports()
    {
        var graph = RacOrganization.Leaders.Concat(new[]
        {
            Member("fixture-old", "carlos"), Member("fixture-new", "rebeca")
        });
        var result = RacOrganizationSuccessionPolicy.PreviewReassignments(graph, "fixture-old", "fixture-new");
        Assert.Equal("SUCCESSION_SUPERVISOR_SCOPE_MISMATCH", result.Reason);
        Assert.Empty(result.Reassignments);
        Assert.False(result.FoundingScopePreserved);
        NoAuthority(result);
    }

    [Fact]
    public void SameFoundingScopeWithNoReportsStillDoesNotVerifyContinuity()
    {
        var graph = RacOrganization.Leaders.Concat(new[]
        {
            Member("fixture-old", "carlos"), Member("fixture-new", "carlos")
        });
        var result = RacOrganizationSuccessionPolicy.PreviewReassignments(graph, "fixture-old", "fixture-new");
        Assert.True(result.FoundingScopePreserved);
        Assert.Empty(result.Reassignments);
        NoAuthority(result);
    }

    [Theory]
    [InlineData("fixture-child-a")]
    [InlineData("fixture-grandchild")]
    public void DescendantSuccessorRemainsCycleInvalidWithinSameFoundingScope(string successor)
    {
        var result = RacOrganizationSuccessionPolicy.PreviewReassignments(Graph(), "fixture-old", successor);
        Assert.Equal("SUCCESSION_GRAPH_INVALID", result.Reason);
        Assert.False(result.FoundingScopePreserved);
        Assert.Empty(result.Reassignments);
        NoAuthority(result);
    }

    [Fact]
    public void CompatibleNonFoundingAncestorCanBePreviewedWithoutChangingOtherEdges()
    {
        var graph = Graph("fixture-new", "carlos");
        var result = RacOrganizationSuccessionPolicy.PreviewReassignments(graph, "fixture-old", "fixture-new");
        Assert.True(result.FoundingScopePreserved);
        Assert.Equal(2, result.Reassignments.Count);
        Assert.Equal("fixture-new", graph.Single(x => x.Id == "fixture-old").ReportsTo);
        NoAuthority(result);
    }

    [Theory]
    [InlineData("ana", "fixture-new")]
    [InlineData("carlos", "fixture-new")]
    [InlineData("rebeca", "fixture-new")]
    [InlineData("fixture-old", "ana")]
    [InlineData("fixture-old", "carlos")]
    [InlineData("fixture-old", "rebeca")]
    public void FounderCannotBeOutgoingOrSuccessor(string outgoing, string successor)
    {
        var result = RacOrganizationSuccessionPolicy.PreviewReassignments(Graph(), outgoing, successor);
        Assert.Equal("ESSENTIAL_REVIEW_REQUIRED", result.Reason);
        Assert.False(result.FoundingScopePreserved);
        Assert.Empty(result.Reassignments);
        NoAuthority(result);
    }

    [Fact]
    public void DistinctIdentityAndExactRoleRequired()
    {
        var graph = Graph();
        var same = RacOrganizationSuccessionPolicy.PreviewReassignments(graph, "fixture-old", "fixture-old");
        Assert.Equal("DISTINCT_SUCCESSOR_REQUIRED", same.Reason);
        Assert.Empty(same.Reassignments);
        NoAuthority(same);
        var otherRole = graph.Select(x => x.Id == "fixture-new" ? x with { Role = "audit" } : x);
        var mismatch = RacOrganizationSuccessionPolicy.PreviewReassignments(otherRole, "fixture-old", "fixture-new");
        Assert.Equal("SUCCESSOR_ROLE_OR_ASSET_MISMATCH", mismatch.Reason);
        Assert.False(mismatch.FoundingScopePreserved);
        Assert.Empty(mismatch.Reassignments);
        NoAuthority(mismatch);
    }

    [Theory]
    [InlineData("FIXTURE-OLD", "fixture-new")]
    [InlineData("fixture-old", "fixture-NEW")]
    [InlineData("missing", "fixture-new")]
    [InlineData("fixture-old", "unknown")]
    public void RequiresExactExistingOpaqueIdentities(string outgoing, string successor) =>
        Assert.Throws<ArgumentException>(() => RacOrganizationSuccessionPolicy.PreviewReassignments(Graph(), outgoing, successor));

    [Fact]
    public void RejectsInvalidInventoryEvenWhenOutgoingAndSuccessorArePresent()
    {
        var graph = Graph();
        Assert.Throws<ArgumentException>(() => RacOrganizationSuccessionPolicy.PreviewReassignments(
            graph.Concat(new[] { Member("FIXTURE-OLD", "carlos") }), "fixture-old", "fixture-new"));
        Assert.Throws<ArgumentException>(() => RacOrganizationSuccessionPolicy.PreviewReassignments(
            graph.Select(x => x.Id == "carlos" ? x with { ReportsTo = "rebeca" } : x), "fixture-old", "fixture-new"));
        Assert.Throws<ArgumentException>(() => RacOrganizationSuccessionPolicy.PreviewReassignments(
            graph.Select(x => x.Id == "fixture-anchor" ? x with { ReportsTo = "fixture-new" } : x), "fixture-old", "fixture-new"));
    }

    [Fact]
    public void RejectsOversizedGraphWithoutEnumeratingUnboundedSource()
    {
        var seen = 0;
        IEnumerable<RacOrganization.Agent> Oversized()
        {
            while (true)
            {
                seen++;
                if (seen > 10001) throw new InvalidOperationException("Bound exceeded");
                yield return Member("fixture-" + seen, "carlos");
            }
        }
        Assert.Throws<ArgumentException>(() => RacOrganizationSuccessionPolicy.PreviewReassignments(
            Oversized(), "fixture-old", "fixture-new"));
        Assert.Equal(10001, seen);
    }
}
