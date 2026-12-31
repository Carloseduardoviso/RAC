using System.Text.Json;
using Cohort=RAC.Application.RacSyntheticUniversityCohortReview;
using Archive=RAC.Application.RacSyntheticUniversityCohortArchive;

namespace RAC.Application;

/// <summary>Documentary comparison of two explicitly selected aggregate fixture reports.</summary>
public static class RacSyntheticUniversityCohortHistoryComparison
{
    public sealed record CohortCounts(int MemberCount,int CurriculumMemberCount,
        int UnknownCurriculumMembers,int TotalRequiredModuleAssignments);

    public sealed record Selection(string ArchiveSha256,DateTimeOffset AsOf,string SourceStatus,
        CohortCounts Counts,string VersionStatus,IReadOnlyList<string> VersionIdentities)
    {
        public bool Conflict=>VersionIdentities.Count>1;
    }

    public sealed record ModuleDelta(int RequiredMembers,int CatalogCoveredMembers,
        int NoDeclarations,int RecentUnverified,int StaleDeclarations,int ReviewRecommended);

    public sealed record ModuleComparison(string ModuleId,string Presence,
        Cohort.ModuleRow? BaseCounts,Cohort.ModuleRow? ReviewCounts,ModuleDelta? Delta);

    public sealed record Report(Selection Base,Selection Review,string CutoffRelation,
        CohortCounts Delta,IReadOnlyList<ModuleComparison> Modules)
    {
        public string Scope=>"SYNTHETIC_ONLY";
        public bool SameDocument=>Base.ArchiveSha256==Review.ArchiveSha256&&Base.AsOf==Review.AsOf;
        public bool PracticeVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool CertificationAuthorized=>false;
        public bool CareerAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Compare(RacSyntheticUniversityCohortArchiveStore store,
        string baseIdentity,DateTimeOffset baseCutoff,string reviewIdentity,DateTimeOffset reviewCutoff)
    {
        ArgumentNullException.ThrowIfNull(store);
        // Reopen exactly what the caller selected; no latest-version fallback.
        var baseline=store.Query(baseIdentity,baseCutoff);
        var review=store.Query(reviewIdentity,reviewCutoff);
        var leftVersions=store.QueryAtCutoff(baseline.AsOf);
        var rightVersions=baseline.AsOf==review.AsOf?leftVersions:store.QueryAtCutoff(review.AsOf);
        var left=Describe(baseline,leftVersions);
        var right=Describe(review,rightVersions);
        var a=baseline.Report.Modules.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var b=review.Report.Modules.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var modules=a.Keys.Union(b.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(module=>
        {
            a.TryGetValue(module,out var previous);
            b.TryGetValue(module,out var current);
            var presence=previous is null?"REVIEW_ONLY":current is null?"BASE_ONLY":"BOTH";
            return new ModuleComparison(module,presence,previous,current,previous is null||current is null?null:
                new ModuleDelta(current.RequiredMembers-previous.RequiredMembers,
                    current.CatalogCoveredMembers-previous.CatalogCoveredMembers,
                    current.NoDeclarations-previous.NoDeclarations,current.RecentUnverified-previous.RecentUnverified,
                    current.StaleDeclarations-previous.StaleDeclarations,current.ReviewRecommended-previous.ReviewRecommended));
        }).ToArray();
        var relation=review.AsOf>baseline.AsOf?"REVIEW_LATER":review.AsOf<baseline.AsOf?"REVIEW_EARLIER":"SAME_CUTOFF";
        return new(left,right,relation,new(right.Counts.MemberCount-left.Counts.MemberCount,
            right.Counts.CurriculumMemberCount-left.Counts.CurriculumMemberCount,
            right.Counts.UnknownCurriculumMembers-left.Counts.UnknownCurriculumMembers,
            right.Counts.TotalRequiredModuleAssignments-left.Counts.TotalRequiredModuleAssignments),
            Array.AsReadOnly(modules));
    }

    public static void ExportJson(Stream destination,RacSyntheticUniversityCohortArchiveStore store,
        string baseIdentity,DateTimeOffset baseCutoff,string reviewIdentity,DateTimeOffset reviewCutoff)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||destination.CanSeek&&(destination.Position!=0||destination.Length!=0))
            throw new ArgumentException("Use an empty fictional comparison destination.",nameof(destination));
        var report=Compare(store,baseIdentity,baseCutoff,reviewIdentity,reviewCutoff);
        destination.Write(JsonSerializer.SerializeToUtf8Bytes(new
        {SchemaVersion=1,DocumentType="SYNTHETIC_UNIVERSITY_COHORT_HISTORY_COMPARISON",Report=report},
            new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true,NewLine="\n"}));
    }

    private static Selection Describe(Archive.Snapshot selected,RacSyntheticUniversityCohortArchiveStore.CutoffVersions versions)
    {
        var identities=versions.Versions.Select(x=>x.ArchiveSha256).Order(StringComparer.Ordinal).ToArray();
        if(!identities.Contains(selected.ArchiveSha256,StringComparer.Ordinal))
            throw new InvalidDataException("Selected fictional report no longer present in cutoff view.");
        var report=selected.Report;
        return new(selected.ArchiveSha256,selected.AsOf,report.Status,
            new(report.MemberCount,report.CurriculumMemberCount,report.UnknownCurriculumMembers,
                report.TotalRequiredModuleAssignments),versions.Status,Array.AsReadOnly(identities));
    }
}