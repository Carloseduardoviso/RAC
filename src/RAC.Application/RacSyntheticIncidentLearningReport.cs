using System.Security.Cryptography;
using System.Text.Json;
using Receipt = RAC.Application.RacTechnicalIncidentLearning;
using Source = RAC.Application.RacSyntheticIncidentReportSource;
using SourceRow = RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;
using Window = RAC.Application.RacExecutiveReportPeriods.Window;

namespace RAC.Application;

/// <summary>
/// Retrospective report of ordinary fictional software interruptions and separately
/// declared review receipts. No runtime inspection, graph activation or evidence access.
/// </summary>
public static class RacSyntheticIncidentLearningReport
{
    private static readonly RacBrainScope Scope=new("DEPARTMENT","demo-engineering");
    public enum Category { Build,Test,Documentation,Performance,Configuration }
    public sealed record Binding(string EventId,Category Category,Receipt.Receipt? Review);
    public sealed record Row(string EventId,DateOnly Date,int StartSecond,Category? DeclaredCategory,
        string Status,string? ReleaseCommit,string? TestOutcome,string? ReviewDisposition,string? ReceiptSha256);
    public sealed record View(Window Period,DateTimeOffset ReviewAsOfUtc,IReadOnlyList<SourceRow> Metrics,
        IReadOnlyList<Row> Rows,string EvidenceSha256)
    {
        public int KnownReviewedCount=>Rows.Count(r=>r.ReviewDisposition=="REVIEWED");
        public int KnownRejectedCount=>Rows.Count(r=>r.ReviewDisposition=="REJECTED");
        public int UnavailableReviewCount=>Rows.Count(r=>r.ReviewDisposition is null);
        public int? ReviewedCount=>UnavailableReviewCount==0?KnownReviewedCount:null;
        public int? RejectedCount=>UnavailableReviewCount==0?KnownRejectedCount:null;
        public bool SourceAuthenticityVerified=>false;
        public bool ReviewerAuthenticated=>false;
        public bool LessonValidated=>false;
        public bool DeploymentAuthorized=>false;
    }

    public static View Build(string environment,string portfolio,Window window,IReadOnlyList<Source.Day> days,
        IReadOnlyList<Binding> bindings,DateTimeOffset reviewAsOf)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(bindings);
        if(days.Count>366||bindings.Count>36600)
            throw new ArgumentException("Bounded fictional report required.");
        var declaredDays=days.ToArray();
        if(declaredDays.Length>366||declaredDays.Any(d=>d is null||d.Intervals is null||d.Intervals.Count>100))
            throw new ArgumentException("Invalid fictional days.");
        var captured=declaredDays.Select(d=>new Source.Day(d.Date,d.Intervals.ToArray())).ToArray();
        var metrics=Source.Build(environment,portfolio,window,captured);
        var asOf=reviewAsOf.ToUniversalTime();
        if(asOf<new DateTimeOffset(window.EndExclusive.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc)))
            throw new ArgumentException("Review cutoff must follow the closed fictional period.",nameof(reviewAsOf));

        var events=captured.SelectMany(d=>d.Intervals.Select(i=>(Date:d.Date,Interval:i)))
            .ToDictionary(x=>x.Interval.EventId,StringComparer.Ordinal);
        var map=new Dictionary<string,Binding>(StringComparer.Ordinal);
        var incidentIds=new HashSet<Guid>();
        foreach(var binding in bindings)
        {
            if(binding is null||string.IsNullOrEmpty(binding.EventId)||!events.TryGetValue(binding.EventId,out var incident)||
                !Enum.IsDefined(binding.Category)||!map.TryAdd(binding.EventId,binding))
                throw new ArgumentException("Invalid, duplicate or unrelated fictional incident binding.");
            if(binding.Review is null)continue;
            var d=binding.Review.Declaration;
            var start=new DateTimeOffset(incident.Date.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc))
                .AddSeconds(incident.Interval.StartSecond);
            if(d is null||d.Scope!=Scope||d.IncidentUtc!=start)
                throw new ArgumentException("Mismatched fictional incident receipt declaration.");
            var sealedReceipt=Receipt.Seal(d);
            if(sealedReceipt.ReceiptSha256!=binding.Review.ReceiptSha256||!incidentIds.Add(d.IncidentId))
                throw new ArgumentException("Invalid or duplicate fictional incident receipt.");
        }

        var rows=events.Values.OrderBy(x=>x.Date).ThenBy(x=>x.Interval.EventId,StringComparer.Ordinal).Select(x=>
        {
            var id=x.Interval.EventId;
            Row Missing(Category? category,string status)=>new(id,x.Date,x.Interval.StartSecond,category,status,null,null,null,null);
            if(!map.TryGetValue(id,out var binding))
                return Missing(null,"BINDING_UNDECLARED");
            var receipt=binding.Review;
            // Valid future declarations remain unavailable at the historical review cutoff.
            if(receipt is null||receipt.Declaration.ReviewedUtc>asOf)
                return Missing(binding.Category,"REVIEW_UNAVAILABLE");
            var d=receipt.Declaration;
            return new Row(id,x.Date,x.Interval.StartSecond,binding.Category,
                d.ExpiresUtc<=asOf?"DECLARED_REVIEW_EXPIRED":"DECLARED_REVIEW_AVAILABLE",
                d.ReleaseCommit,d.TestOutcome,d.ReviewDisposition,receipt.ReceiptSha256);
        }).ToArray();
        var evidence=EvidenceDigest(environment,portfolio,window,asOf,metrics,rows);
        return new(window,asOf,metrics,Array.AsReadOnly(rows),evidence);
    }

    public static void ExportJson(Stream destination,string environment,string portfolio,Window window,
        IReadOnlyList<Source.Day> days,IReadOnlyList<Binding> bindings,DateTimeOffset reviewAsOf)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Length!=0||destination.Position!=0)
            throw new ArgumentException("Use an empty fictional report destination.",nameof(destination));
        var report=Build(environment,portfolio,window,days,bindings,reviewAsOf);
        var bytes=EncodeExport(report);
        if(bytes.Length>24*1024*1024)throw new InvalidDataException("Fictional report exceeds export limit.");
        destination.Write(bytes);
    }

    internal static string EvidenceDigest(string environment,string portfolio,Window window,
        DateTimeOffset asOf,IReadOnlyList<SourceRow> metrics,IReadOnlyList<Row> rows)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_INCIDENT_LEARNING_REPORT_V1",Environment=environment,Portfolio=portfolio,
            Period=window,ReviewAsOfUtc=asOf,Metrics=metrics,Rows=rows
        })));

    internal static byte[] EncodeExport(View report)=>JsonSerializer.SerializeToUtf8Bytes(new
    {
        Schema="RAC_SYNTHETIC_INCIDENT_LEARNING_REPORT_EXPORT_V1",Scope="SYNTHETIC_ONLY",Report=report
    });
}