using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Bounded preflight of a consultative workflow declaration, not a workflow
/// engine, an approval, a transport or a proof of prior-version custody.</summary>
public static class RacConsultativeWorkflowPreflight
{
    public const int MaxNodes = 32;
    public const int MaxNodeTimeoutSeconds = 300;
    public const int MaxDeclaredSeconds = 3600;
    private const string Request = "TaskRequest";
    private const string Report = "Report";
    private const string Notice = "RiskNotice";
    private const string Review = "ConsultativeReview";

    public sealed record Node(string Id,string Kind,string Sender,string Recipient,string Activity,
        int TimeoutSeconds,int Attempts,IReadOnlyList<string> DependsOn);
    public sealed record Declaration(Guid WorkflowId,int Revision,string? PreviousDeclarationSha256,
        IReadOnlyList<Node> Nodes);
    public sealed record Result(string Status,IReadOnlyList<string> OrderedNodeIds,
        int WorstCaseDeclaredSeconds,string DeclarationSha256)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
        public bool PublicationAuthorized => false;
        public bool RiskApprovalAuthenticated => false;
        public bool TransportAuthorized => false;
    }

    public static Result Assess(Declaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        if (declaration.WorkflowId == Guid.Empty || declaration.Revision < 1 ||
            (declaration.Revision == 1 ? declaration.PreviousDeclarationSha256 is not null :
                !CanonicalDigest(declaration.PreviousDeclarationSha256)) ||
            declaration.Nodes is null || declaration.Nodes.Count is < 4 or > MaxNodes)
            throw Invalid();

        var nodes = new Dictionary<string,Node>(StringComparer.Ordinal);
        var totalSeconds = 0;
        foreach (var source in declaration.Nodes)
        {
            if (source is null || !CanonicalId(source.Id) || source.DependsOn is null ||
                source.DependsOn.Count > MaxNodes || source.TimeoutSeconds is < 1 or > MaxNodeTimeoutSeconds ||
                source.Attempts is < 1 or > RacAgentEventOutbox.MaxAttempts)
                throw Invalid();
            var dependencies = source.DependsOn.ToArray();
            if (dependencies.Any(x => !CanonicalId(x) || x == source.Id) ||
                dependencies.Distinct(StringComparer.Ordinal).Count() != dependencies.Length)
                throw Invalid();
            var node = source with { DependsOn = Array.AsReadOnly(dependencies) };
            ValidateComponent(node,declaration.WorkflowId);
            if (!nodes.TryAdd(node.Id,node)) throw Invalid();
            totalSeconds += node.TimeoutSeconds * node.Attempts;
        }
        if (totalSeconds > MaxDeclaredSeconds ||
            nodes.Values.Any(x => x.DependsOn.Any(d => !nodes.ContainsKey(d))))
            throw Invalid();

        var requests = nodes.Values.Where(x => x.Kind == Request).ToArray();
        var reports = nodes.Values.Where(x => x.Kind == Report).ToArray();
        var notices = nodes.Values.Where(x => x.Kind == Notice).ToArray();
        var reviews = nodes.Values.Where(x => x.Kind == Review).ToArray();
        if (requests.Length == 0 || reports.Length != requests.Length ||
            notices.Length != 1 || reviews.Length != 1)
            throw Invalid();

        // A request may depend only on previous reports. A report must be the
        // single matching response to exactly one request, not an unrelated
        // result or a second purported completion of the same demand.
        if (requests.Any(x => x.DependsOn.Any(d => nodes[d].Kind != Report)))
            throw Invalid();
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var report in reports)
        {
            if (report.DependsOn.Count != 1 ||
                !nodes.TryGetValue(report.DependsOn[0],out var request) ||
                request.Kind != Request || request.Sender != report.Recipient ||
                request.Recipient != report.Sender || request.Activity != report.Activity ||
                !reported.Add(request.Id))
                throw Invalid();
        }

        // The fixed risk notice is a structural dependency only. It neither
        // authenticates independent risk approval nor authorizes execution.
        var expectedReports = reports.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        if (!expectedReports.SetEquals(notices[0].DependsOn) ||
            reviews[0].DependsOn.Count != 1 || reviews[0].DependsOn[0] != notices[0].Id)
            throw Invalid();

        var order = TopologicalOrder(nodes);
        if (order[^1] != reviews[0].Id) throw Invalid();

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_CONSULTATIVE_WORKFLOW_DECLARATION_V1",
            declaration.WorkflowId,declaration.Revision,declaration.PreviousDeclarationSha256,
            Nodes = nodes.Values.OrderBy(x => x.Id,StringComparer.Ordinal).Select(x => new
            {
                x.Id,x.Kind,x.Sender,x.Recipient,x.Activity,x.TimeoutSeconds,x.Attempts,
                DependsOn = x.DependsOn.OrderBy(d => d,StringComparer.Ordinal).ToArray()
            }).ToArray()
        })));
        return new("CONSULTATIVE_WORKFLOW_PREFLIGHT_ONLY",Array.AsReadOnly(order),totalSeconds,digest);
    }

    private static void ValidateComponent(Node node,Guid correlation)
    {
        RacMessageKind kind;
        switch (node.Kind)
        {
            case Request:
                if (!RacSpecialistSchedulePlan.Entries.Any(x =>
                    x.Leader == node.Sender && x.Specialist == node.Recipient && x.Activity == node.Activity))
                    throw Invalid();
                kind = RacMessageKind.TaskRequest;
                break;
            case Report:
                if (!RacSpecialistSchedulePlan.Entries.Any(x =>
                    x.Specialist == node.Sender && x.Leader == node.Recipient && x.Activity == node.Activity))
                    throw Invalid();
                kind = RacMessageKind.Report;
                break;
            case Notice:
                if (node.Sender != "carlos" || node.Recipient != "ana" ||
                    node.Activity != "RISK_NOTICE" || node.Attempts != 1) throw Invalid();
                kind = RacMessageKind.RiskNotice;
                break;
            case Review:
                if (node.Sender != "ana" || node.Recipient != "" ||
                    node.Activity != "CONSULTATIVE_REVIEW" || node.Attempts != 1) throw Invalid();
                return; // Terminal declaration, not a message/approval.
            default:
                throw Invalid();
        }
        // Reuse existing route authority on a fixed, discarded in-memory
        // message. No content from the caller, event store, or delivery.
        try
        {
            _ = RacAgentCommunication.Create(node.Sender,node.Recipient,kind,
                "WORKFLOW_PREFLIGHT_ONLY",correlation,DateTimeOffset.UnixEpoch);
        }
        catch (InvalidOperationException) { throw Invalid(); }
    }

    private static string[] TopologicalOrder(Dictionary<string,Node> nodes)
    {
        var remaining = nodes.Values.ToDictionary(x => x.Id,x => x.DependsOn.Count,StringComparer.Ordinal);
        var ready = new SortedSet<string>(remaining.Where(x => x.Value == 0).Select(x => x.Key),StringComparer.Ordinal);
        var order = new List<string>(nodes.Count);
        while (ready.Count != 0)
        {
            var next = ready.Min!;
            ready.Remove(next);
            order.Add(next);
            foreach (var node in nodes.Values)
                if (node.DependsOn.Contains(next,StringComparer.Ordinal) && --remaining[node.Id] == 0)
                    ready.Add(node.Id);
        }
        if (order.Count != nodes.Count) throw Invalid();
        return order.ToArray();
    }

    private static bool CanonicalId(string? value) =>
        value is { Length: > 0 and <= 32 } && value[0] is >= 'a' and <= 'z' &&
        value[^1] != '-' && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static bool CanonicalDigest(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static ArgumentException Invalid() => new("Invalid consultative workflow declaration.");
}
