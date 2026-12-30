using Snapshot=RAC.Application.RacSyntheticDocumentRevisionArchive.Snapshot;
using Group=RAC.Application.RacSyntheticDocumentRevisionReview.RevisionGroup;

namespace RAC.Application;

/// <summary>Read-only historical consultation of a declared fictional snapshot.
/// Matching groups remain intact, including competing values and their declared source references.</summary>
public static class RacSyntheticDocumentArchiveQuery
{
    public sealed record Filter(string? Topic=null,int? Version=null,string? SourceId=null,bool ConflictsOnly=false);
    public sealed record Result(string SnapshotEvidenceSha256,Filter Selection,IReadOnlyList<Group> Groups)
    {
        public bool IndependentValidationVerified=>false;
        public bool RecordsModified=>false;
    }
    public sealed record GroupKey(string Topic,int Version);
    public sealed record Difference(string PriorEvidenceSha256,string CandidateEvidenceSha256,IReadOnlyList<string> AddedIds,
        IReadOnlyList<string> MissingIds,IReadOnlyList<string> ChangedIds,IReadOnlyList<GroupKey> NewConflicts)
    {
        public bool IsAppendOnly=>MissingIds.Count==0&&ChangedIds.Count==0;
        public bool RecordsModified=>false;
        public bool IndependentValidationVerified=>false;
    }

    public static Result Search(Snapshot snapshot,Filter filter)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(filter);
        if((filter.Topic is not null&&!Demo(filter.Topic))||(filter.SourceId is not null&&!Demo(filter.SourceId))||
            filter.Version is <1 or >1000000)
            throw new ArgumentException("Invalid fictional archive query.");
        var groups=snapshot.Review.Groups.Where(g=>
            (filter.Topic is null||g.Topic==filter.Topic)&&(filter.Version is null||g.Version==filter.Version)&&
            (!filter.ConflictsOnly||g.Status=="CONFLICTING_VALUES")&&
            (filter.SourceId is null||g.Values.Any(v=>v.Evidence.Any(e=>e.SourceId==filter.SourceId)))).ToArray();
        return new(snapshot.Review.EvidenceSha256,filter,Array.AsReadOnly(groups));
    }

    public static Difference Compare(Snapshot prior,Snapshot candidate)
    {
        ArgumentNullException.ThrowIfNull(prior);
        ArgumentNullException.ThrowIfNull(candidate);
        var left=prior.Entries.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var right=candidate.Entries.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var added=right.Keys.Except(left.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var missing=left.Keys.Except(right.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var changed=left.Keys.Intersect(right.Keys,StringComparer.Ordinal).Where(id=>left[id]!=right[id])
            .Order(StringComparer.Ordinal).ToArray();
        var earlierConflicts=prior.Review.Groups.Where(g=>g.Status=="CONFLICTING_VALUES")
            .Select(g=>new GroupKey(g.Topic,g.Version)).ToHashSet();
        var newConflicts=candidate.Review.Groups.Where(g=>g.Status=="CONFLICTING_VALUES")
            .Select(g=>new GroupKey(g.Topic,g.Version)).Where(k=>!earlierConflicts.Contains(k))
            .OrderBy(k=>k.Topic,StringComparer.Ordinal).ThenBy(k=>k.Version).ToArray();
        return new(prior.Review.EvidenceSha256,candidate.Review.EvidenceSha256,
            Array.AsReadOnly(added),Array.AsReadOnly(missing),Array.AsReadOnly(changed),Array.AsReadOnly(newConflicts));
    }

    private static bool Demo(string value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}
