using System.Security.Cryptography;
using System.Text.Json;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;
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

    public sealed record EntryChange(string Id,string Status,Entry? Prior,Entry? Candidate);
    public sealed record GroupChange(GroupKey Key,string Status,Group? Prior,Group? Candidate);
    public sealed record ComparisonReport(Difference Summary,IReadOnlyList<EntryChange> Entries,
        IReadOnlyList<GroupChange> Groups,string EvidenceSha256)
    {
        public bool RecordsModified=>false;
        public bool IndependentValidationVerified=>false;
        public bool SelectionMade=>false;
    }

    /// <summary>Describe both declarations and both complete revision groups, without choosing a value.</summary>
    public static ComparisonReport DescribeComparison(Snapshot prior,Snapshot candidate)
    {
        var summary=Compare(prior,candidate);
        var left=prior.Entries.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var right=candidate.Entries.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var ids=summary.AddedIds.Concat(summary.MissingIds).Concat(summary.ChangedIds).Order(StringComparer.Ordinal);
        var entries=ids.Select(id=>
        {
            left.TryGetValue(id,out var before);
            right.TryGetValue(id,out var after);
            return new EntryChange(id,before is null?"ADDED":after is null?"MISSING":"CHANGED",before,after);
        }).ToArray();

        var leftGroups=prior.Review.Groups.ToDictionary(g=>new GroupKey(g.Topic,g.Version));
        var rightGroups=candidate.Review.Groups.ToDictionary(g=>new GroupKey(g.Topic,g.Version));
        var groups=leftGroups.Keys.Concat(rightGroups.Keys).Distinct().OrderBy(x=>x.Topic,StringComparer.Ordinal)
            .ThenBy(x=>x.Version).Select(key=>
        {
            leftGroups.TryGetValue(key,out var before);
            rightGroups.TryGetValue(key,out var after);
            return new GroupChange(key,GroupStatus(before,after),before,after);
        }).ToArray();

        var evidence=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_DOCUMENT_COMPARISON_V1",Summary=summary,Entries=entries,Groups=groups
        })));
        return new(summary,Array.AsReadOnly(entries),Array.AsReadOnly(groups),evidence);
    }

    private static string GroupStatus(Group? before,Group? after)
    {
        if(before is null)return "GROUP_ADDED";
        if(after is null)return "GROUP_MISSING";
        bool earlierConflict=before.Status=="CONFLICTING_VALUES";
        bool laterConflict=after.Status=="CONFLICTING_VALUES";
        var unchanged=before.Status==after.Status&&before.Values.SelectMany(v=>v.Evidence)
            .SequenceEqual(after.Values.SelectMany(v=>v.Evidence));
        if(unchanged)return earlierConflict?"CONFLICT_UNCHANGED":"UNCHANGED";
        if(earlierConflict&&laterConflict)return "CONFLICT_CHANGED";
        if(earlierConflict)return "CONFLICT_NO_LONGER_DECLARED";
        if(laterConflict)return "CONFLICT_INTRODUCED";
        return "GROUP_CHANGED";
    }

    public static void ExportComparisonJson(Stream destination,Snapshot prior,Snapshot candidate)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use an empty fictional comparison destination.",nameof(destination));
        var report=DescribeComparison(prior,candidate);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_DOCUMENT_COMPARISON_EXPORT_V1",Scope="SYNTHETIC_ONLY",Report=report
        });
        if(bytes.Length>8*1024*1024)throw new InvalidDataException("Fictional comparison exceeds export limit.");
        destination.Write(bytes);
    }

    private static bool Demo(string value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}
