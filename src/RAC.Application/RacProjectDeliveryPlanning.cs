using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Consultative project plan over caller-supplied Master Plan IDs and evidence.
// Not a task executor, status transition, Git client, or independent acceptance.
public sealed record RacProjectDeliveryItem(string Id,string RequirementId,string OwnerId,string Objective,
    DateTimeOffset DueUtc,int EstimatedHours,IReadOnlyList<string> Dependencies,IReadOnlyList<string> AcceptanceCriteria);
public sealed record RacProjectAcceptanceEvidence(string TaskId,string CriterionId,string ReviewerId,string EvidenceSha256,
    bool Accepted,DateTimeOffset ReviewedUtc);
public sealed record RacProjectDeliveryView(string Id,string RequirementId,string OwnerId,string Objective,DateTimeOffset DueUtc,
    int EstimatedHours,int EarliestFinishHours,bool EstimatedDeadlineExceeded,int DeclaredAcceptedCriteria,
    int DeclaredRejectedCriteria,int RequiredCriteria,string Status,IReadOnlyList<string> BlockedBy);
public sealed record RacProjectDeliveryReport(string Status,IReadOnlyList<string> Reasons,DateTimeOffset AsOfUtc,
    int? EstimatedCriticalHours,IReadOnlyList<string> CriticalPath,IReadOnlyList<RacProjectDeliveryView> Deliveries,
    string? EvidenceSha256)
{
    public bool MasterInventoryVerified=>false;
    public bool IndependentEvidenceVerified=>false;
    public bool ExecutionAuthorized=>false;
    public bool HomologationAuthorized=>false;
    public bool GitSynchronizationAuthorized=>false;
    public bool TradingAuthorized=>false;
}

public static class RacProjectDeliveryPlanning
{
    private const int MaxItems=2000;
    private const int MaxEdges=20000;
    private const int MaxCriteria=20000;
    private const int MaxHours=10000;

    public static RacProjectDeliveryReport Evaluate(IReadOnlyList<string> knownRequirementIds,
        IReadOnlyList<RacProjectDeliveryItem> items,IReadOnlyList<RacProjectAcceptanceEvidence> reviews,DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(knownRequirementIds);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(reviews);
        asOf=asOf.ToUniversalTime();
        if(knownRequirementIds.Count is <1 or >10000||items.Count is <1 or >MaxItems||reviews.Count>MaxCriteria||
            knownRequirementIds.Any(x=>!ValidRequirement(x))||
            knownRequirementIds.Distinct(StringComparer.Ordinal).Count()!=knownRequirementIds.Count||
            items.Any(x=>x is null||!ValidId(x.Id)||!ValidRequirement(x.RequirementId)||!ValidId(x.OwnerId)||
                string.IsNullOrWhiteSpace(x.Objective)||x.Objective.Length>500||x.Objective.Any(char.IsControl)||
                x.Objective!=x.Objective.Trim()||x.DueUtc==default||x.EstimatedHours is <1 or >MaxHours||
                x.Dependencies is null||x.Dependencies.Count>MaxItems||x.Dependencies.Any(y=>!ValidId(y))||
                x.Dependencies.Distinct(StringComparer.Ordinal).Count()!=x.Dependencies.Count||
                x.AcceptanceCriteria is null||x.AcceptanceCriteria.Count is <1 or >100||
                x.AcceptanceCriteria.Any(y=>!ValidId(y))||
                x.AcceptanceCriteria.Distinct(StringComparer.Ordinal).Count()!=x.AcceptanceCriteria.Count)||
            items.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=items.Count||
            items.Sum(x=>x.Dependencies.Count)>MaxEdges||items.Sum(x=>x.AcceptanceCriteria.Count)>MaxCriteria)
            throw new ArgumentException("Invalid project delivery dimensions or identity.");

        var known=knownRequirementIds.ToHashSet(StringComparer.Ordinal);
        var nodes=items.Select(x=>x with {DueUtc=x.DueUtc.ToUniversalTime(),
            Dependencies=Array.AsReadOnly(x.Dependencies.OrderBy(y=>y,StringComparer.Ordinal).ToArray()),
            AcceptanceCriteria=Array.AsReadOnly(x.AcceptanceCriteria.OrderBy(y=>y,StringComparer.Ordinal).ToArray())})
            .ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        if(nodes.Values.Any(x=>!known.Contains(x.RequirementId)))reasons.Add("UNKNOWN_MASTER_REQUIREMENT");
        if(nodes.Values.SelectMany(x=>x.Dependencies).Any(x=>!nodes.ContainsKey(x)))reasons.Add("UNKNOWN_DEPENDENCY");
        if(reasons.Count>0)return Invalid("INVALID_PLAN",reasons,asOf);

        // Iterative Kahn traversal. Ties use ordinal IDs, not insertion order.
        var successors=nodes.Keys.ToDictionary(x=>x,_=>new List<string>(),StringComparer.Ordinal);
        var indegree=nodes.Values.ToDictionary(x=>x.Id,x=>x.Dependencies.Count,StringComparer.Ordinal);
        foreach(var node in nodes.Values)
            foreach(var dependency in node.Dependencies)successors[dependency].Add(node.Id);
        var ready=new SortedSet<string>(indegree.Where(x=>x.Value==0).Select(x=>x.Key),StringComparer.Ordinal);
        var sequence=new List<string>(nodes.Count);
        var finish=new Dictionary<string,int>(StringComparer.Ordinal);
        var predecessor=new Dictionary<string,string?>(StringComparer.Ordinal);
        while(ready.Count>0)
        {
            var id=ready.Min!;
            ready.Remove(id);
            var node=nodes[id];
            var previous=node.Dependencies.OrderByDescending(x=>finish[x]).ThenBy(x=>x,StringComparer.Ordinal).FirstOrDefault();
            predecessor[id]=previous;
            finish[id]=(previous is null?0:finish[previous])+node.EstimatedHours;
            sequence.Add(id);
            foreach(var successor in successors[id])
                if(--indegree[successor]==0)ready.Add(successor);
        }
        if(sequence.Count!=nodes.Count)
            return Invalid("INVALID_PLAN",new[]{"DEPENDENCY_CYCLE"},asOf);

        var evidence=reviews.ToArray();
        var reviewedCriteria=new HashSet<(string,string)>();
        foreach(var review in evidence)
        {
            if(review is null||!ValidId(review.TaskId)||!ValidId(review.CriterionId)||!ValidId(review.ReviewerId)||
                !ValidDigest(review.EvidenceSha256))
            { reasons.Add("INVALID_REVIEW_IDENTITY");continue; }
            if(!reviewedCriteria.Add((review.TaskId,review.CriterionId)))reasons.Add("DUPLICATE_CRITERION_REVIEW");
            if(review.ReviewedUtc==default||review.ReviewedUtc>asOf)reasons.Add("INVALID_REVIEW_TIME");
            if(!nodes.TryGetValue(review.TaskId,out var item))
            { reasons.Add("UNKNOWN_REVIEW_TASK");continue; }
            if(!item.AcceptanceCriteria.Contains(review.CriterionId,StringComparer.Ordinal))reasons.Add("UNKNOWN_CRITERION");
            if(review.ReviewerId==item.OwnerId)reasons.Add("SELF_REVIEW");
        }
        if(reasons.Count>0)return Invalid("INVALID_EVIDENCE",reasons,asOf);

        var byTask=evidence.ToLookup(x=>x.TaskId,StringComparer.Ordinal);
        var views=new Dictionary<string,RacProjectDeliveryView>(StringComparer.Ordinal);
        foreach(var id in sequence)
        {
            var node=nodes[id];
            var blocked=node.Dependencies.Where(x=>views[x].Status!="DECLARED_ACCEPTED_NOT_HOMOLOGATED").ToArray();
            var accepted=byTask[id].Count(x=>x.Accepted);
            var rejected=byTask[id].Count(x=>!x.Accepted);
            var status=blocked.Length>0?"BLOCKED_DEPENDENCY":
                rejected>0?"ACCEPTANCE_REJECTED":
                accepted==node.AcceptanceCriteria.Count?"DECLARED_ACCEPTED_NOT_HOMOLOGATED":
                accepted>0?"EVIDENCE_INCOMPLETE":"AWAITING_ACCEPTANCE_EVIDENCE";
            views[id]=new(id,node.RequirementId,node.OwnerId,node.Objective,node.DueUtc,node.EstimatedHours,finish[id],
                node.DueUtc-asOf<TimeSpan.FromHours(finish[id]),accepted,rejected,node.AcceptanceCriteria.Count,
                status,Array.AsReadOnly(blocked));
        }

        var end=finish.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key,StringComparer.Ordinal).First();
        var path=new List<string>();
        for(string? id=end.Key;id is not null;id=predecessor[id])path.Add(id);
        path.Reverse();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_PROJECT_DELIVERY_PLAN_V1",AsOfUtc=asOf,
            KnownRequirementIds=known.OrderBy(x=>x,StringComparer.Ordinal),
            Items=nodes.Values.OrderBy(x=>x.Id,StringComparer.Ordinal),
            Reviews=evidence.OrderBy(x=>x.TaskId,StringComparer.Ordinal).ThenBy(x=>x.CriterionId,StringComparer.Ordinal)
                .Select(x=>x with {ReviewedUtc=x.ReviewedUtc.ToUniversalTime()})
        })));
        return new("PLANNING_ONLY",Array.Empty<string>(),asOf,end.Value,path.AsReadOnly(),
            Array.AsReadOnly(views.Values.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray()),digest);
    }

    private static RacProjectDeliveryReport Invalid(string status,IEnumerable<string> reasons,DateTimeOffset asOf)=>
        new(status,Array.AsReadOnly(reasons.ToArray()),asOf,null,Array.Empty<string>(),Array.Empty<RacProjectDeliveryView>(),null);
    private static bool ValidRequirement(string? value)=>value is {Length:>=5 and <=32}&&
        value.Split('.').All(x=>x.Length==2&&x.All(char.IsAsciiDigit));
    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
