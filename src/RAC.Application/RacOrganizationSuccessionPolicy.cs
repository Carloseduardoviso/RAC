namespace RAC.Application;

// Advisory only: no transfer, activation or financial authorization.
public static class RacOrganizationSuccessionPolicy
{
    public sealed record Result(string Reason, bool EligibleForReview)
    {
        public bool TradingAuthorized => false;
    }

    public static Result Evaluate(string outgoingId, string successorId, bool essential,
        int? pendingTasks, int? openPositions, bool memoryVerified, bool successorHomologated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outgoingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(successorId);
        if (string.Equals(outgoingId.Trim(), successorId.Trim(), StringComparison.OrdinalIgnoreCase))
            return new("DISTINCT_SUCCESSOR_REQUIRED", false);
        var drain = RacOrganizationDrainPolicy.Evaluate(outgoingId, essential, pendingTasks, openPositions);
        if (!drain.EligibleForReview)
            return new(drain.State, false);
        if (!memoryVerified || !successorHomologated)
            return new("CONTINUITY_EVIDENCE_REQUIRED", false);
        return new("INDEPENDENT_SUCCESSION_REVIEW", true);
    }

    public sealed record Reassignment(string MemberId, string PreviousSupervisorId, string ProposedSupervisorId);

    public sealed record ReassignmentPreview(string Reason, bool FoundingScopePreserved,
        IReadOnlyList<Reassignment> Reassignments)
    {
        public bool MemoryContinuityVerified => false;
        public bool SuccessorHomologated => false;
        public bool TransferAuthorized => false;
        public bool ActivationAuthorized => false;
        public bool DeactivationAuthorized => false;
        public bool TradingAuthorized => false;
    }

    /// <summary>Structural preview only. A role-compatible successor must remain
    /// in the same founding reporting scope. This does not validate assets,
    /// drain state, credentials, risk veto, training, or memory continuity.</summary>
    public static ReassignmentPreview PreviewReassignments(IEnumerable<RacOrganization.Agent> agents,
        string outgoingId, string successorId)
    {
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentException.ThrowIfNullOrWhiteSpace(outgoingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(successorId);

        // The reader uses the same maximum. Bound enumeration before validation.
        var graph = agents.Take(10001).ToArray();
        if (graph.Length > 10000) throw new ArgumentException("Succession hierarchy capacity exceeded.", nameof(agents));
        RacOrganizationHierarchy.Validate(graph);
        var members = graph.ToDictionary(x => x.Id, StringComparer.Ordinal);
        if (!members.TryGetValue(outgoingId, out var outgoing) || !members.TryGetValue(successorId, out var successor))
            throw new ArgumentException("Unknown succession member.");

        static ReassignmentPreview Block(string reason) => new(reason, false, Array.Empty<Reassignment>());
        if (outgoing.Id == successor.Id) return Block("DISTINCT_SUCCESSOR_REQUIRED");
        var founders = RacOrganization.Leaders.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        if (founders.Contains(outgoing.Id) || founders.Contains(successor.Id)) return Block("ESSENTIAL_REVIEW_REQUIRED");
        if (outgoing.Role != successor.Role) return Block("SUCCESSOR_ROLE_OR_ASSET_MISMATCH");

        // The validated hierarchy reaches Ana. The nearest founding leader is
        // the structural boundary even when intermediate supervisors differ.
        // Do not propose cross-boundary moves, including a preview with no reports.
        string FoundingScope(RacOrganization.Agent member)
        {
            while (!founders.Contains(member.Id))
                member = members[member.ReportsTo!];
            return member.Id;
        }

        if (FoundingScope(outgoing) != FoundingScope(successor))
            return Block("SUCCESSION_SUPERVISOR_SCOPE_MISMATCH");

        // The same hypothetical all-direct-reports graph used by the SQL reader.
        // Validate the whole result atomically: descendant successors create a
        // cycle. No member, name, role or other reporting edge is altered.
        var proposed = graph.Select(x => x.ReportsTo == outgoing.Id
            ? x with { ReportsTo = successor.Id } : x).ToArray();
        try { RacOrganizationHierarchy.Validate(proposed); }
        catch (ArgumentException) { return Block("SUCCESSION_GRAPH_INVALID"); }

        var moves = graph.Where(x => x.ReportsTo == outgoing.Id).OrderBy(x => x.Id, StringComparer.Ordinal)
            .Select(x => new Reassignment(x.Id, outgoing.Id, successor.Id)).ToArray();
        return new("SUCCESSION_SCOPE_PRESERVED", true, Array.AsReadOnly(moves));
    }

}
