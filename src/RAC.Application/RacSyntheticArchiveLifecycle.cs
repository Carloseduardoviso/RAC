using System.Security.Cryptography;
using System.Text.Json;
using Category = RAC.Application.RacSyntheticRetentionCalendar.Category;

namespace RAC.Application;

/// <summary>Read-only reconciliation of fictional archive categories and declared review dates.</summary>
public static class RacSyntheticArchiveLifecycle
{
    public sealed record Entry(string Id, string ArchiveCategory, int DeclaredBytes,
        Category RetentionCategory, DateOnly CreatedOn, int? ReviewAfterDays, bool DeclaredHold);
    public sealed record CategoryRow(string Category, int Count, long DeclaredBytes,
        int Due, int NotDue, int Protected, int Unknown);
    public sealed record Report(DateOnly AsOf, int TotalCount, long TotalDeclaredBytes,
        IReadOnlyList<CategoryRow> Categories, string EvidenceSha256)
    {
        public bool DeletionAuthorized => false;
        public bool ArchivalExecuted => false;
        public string Scope => "SYNTHETIC_ONLY";
    }

    public static Report Review(DateOnly asOf, IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count is < 1 or > 100)
            throw new ArgumentException("Bounded fictional population required.");
        var input = entries.ToArray();
        if (input.Length is < 1 or > 100 || input.Any(x => x is null))
            throw new ArgumentException("Invalid fictional population.");
        var inventory = RacSyntheticArchiveCategorySummary.Summarize(input.Select(x =>
            new RacSyntheticArchiveCategorySummary.Entry(x.Id,x.ArchiveCategory,x.DeclaredBytes)).ToArray());
        input = input.OrderBy(x => x.Id,StringComparer.Ordinal).ToArray();
        var calendar = RacSyntheticRetentionCalendar.Review("SYNTHETIC_ONLY",asOf,input.Select(x =>
            new RacSyntheticRetentionCalendar.Item(x.Id.ToLowerInvariant(),x.RetentionCategory,x.CreatedOn,
                x.ReviewAfterDays,x.DeclaredHold)).ToArray());
        var statuses = calendar.Rows.ToDictionary(x => x.Declaration.Id,x => x.Status,StringComparer.Ordinal);
        var groups = inventory.Categories.Select(category =>
        {
            var members = input.Where(x => x.ArchiveCategory == category.Category)
                .Select(x => statuses[x.Id.ToLowerInvariant()]).ToArray();
            return new CategoryRow(category.Category,category.Count,category.DeclaredBytes,
                members.Count(x => x == "REVIEW_DUE"),members.Count(x => x == "REVIEW_NOT_DUE"),
                members.Count(x => x == "PROTECTED_REVIEW_ONLY"),members.Count(x => x == "REVIEW_DATE_UNKNOWN"));
        }).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_ARCHIVE_LIFECYCLE_V1", AsOf = asOf, Entries = input,
            CalendarEvidence = calendar.EvidenceSha256
        })));
        return new(asOf,inventory.TotalCount,inventory.TotalDeclaredBytes,Array.AsReadOnly(groups),digest);
    }
}