using System.Security.Cryptography;
using System.Text.Json;
using Learning = RAC.Application.RacSyntheticIncidentLearningReport;
using Source = RAC.Application.RacSyntheticIncidentReportSource;

namespace RAC.Application;

/// <summary>
/// Reopens and preserves the canonical exported fictional report bytes. This checks
/// document consistency, not source evidence or the underlying review declarations.
/// </summary>
public static class RacSyntheticIncidentLearningReportArchive
{
    private const int MaxBytes=24*1024*1024;
    private sealed record Envelope(string Schema,string Scope,Learning.View Report);
    public sealed class Snapshot
    {
        private readonly byte[] payload;
        internal Snapshot(string identity,Learning.View report,byte[] bytes)
        { ArchiveSha256=identity;Report=report;payload=bytes; }
        public string ArchiveSha256 {get;}
        public Learning.View Report {get;}
        internal void WriteTo(Stream output)=>output.Write(payload);
    }

    public sealed record MetricDifference(
        RacSyntheticExecutiveReportReconciliation.SourceRow Prior,
        RacSyntheticExecutiveReportReconciliation.SourceRow Candidate)
    {
        public decimal? Delta=>Candidate.Value-Prior.Value;
    }

    public sealed record RowDifference(string EventId,string Status,Learning.Row? Prior,Learning.Row? Candidate);

    public sealed record Comparison(Snapshot Prior,Snapshot Candidate,IReadOnlyList<MetricDifference> Metrics,
        IReadOnlyList<RowDifference> Rows)
    {
        public bool CauseEstablished=>false;
        public bool SelectionMade=>false;
    }

    /// <summary>Describe two explicit archives of the same fictional closed period and scope.
    /// Direction is caller-selected; differences compare declarations, not causes or validated lessons.</summary>
    public static Comparison Compare(Snapshot prior,Snapshot candidate)
    {
        ArgumentNullException.ThrowIfNull(prior);
        ArgumentNullException.ThrowIfNull(candidate);
        var before=prior.Report;
        var after=candidate.Report;
        if(before.Period!=after.Period||before.Metrics[0].Environment!=after.Metrics[0].Environment||
            before.Metrics[0].Portfolio!=after.Metrics[0].Portfolio)
            throw new ArgumentException("Comparison requires the same fictional period and scope.");

        // Read has already verified canonical metric order and unique event identifiers.
        var metrics=before.Metrics.Zip(after.Metrics,(left,right)=>new MetricDifference(left,right)).ToArray();
        var leftRows=before.Rows.ToDictionary(r=>r.EventId,StringComparer.Ordinal);
        var rightRows=after.Rows.ToDictionary(r=>r.EventId,StringComparer.Ordinal);
        var rows=leftRows.Keys.Union(rightRows.Keys,StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal)
            .Select(id=>
            {
                leftRows.TryGetValue(id,out var left);
                rightRows.TryGetValue(id,out var right);
                return new RowDifference(id,left is null?"ADDED":right is null?"MISSING":left==right?"UNCHANGED":"CHANGED",left,right);
            }).ToArray();
        return new(prior,candidate,Array.AsReadOnly(metrics),Array.AsReadOnly(rows));
    }

    /// <summary>Exports an explicit fictional before/after comparison as canonical JSON.
    /// Includes declared metadata only; preserves the separate identities and review cutoffs.</summary>
    public static void ExportComparisonJson(Stream destination,Snapshot prior,Snapshot candidate)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Length!=0||destination.Position!=0)
            throw new ArgumentException("Use an empty fictional comparison destination.",nameof(destination));
        var comparison=Compare(prior,candidate);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_INCIDENT_LEARNING_COMPARISON_EXPORT_V1",Scope="SYNTHETIC_ONLY",
            Report=new
            {
                Prior=Header(comparison.Prior),Candidate=Header(comparison.Candidate),
                comparison.Metrics,comparison.Rows,comparison.CauseEstablished,comparison.SelectionMade
            }
        });
        if(bytes.Length>2*MaxBytes)throw new InvalidDataException("Fictional comparison exceeds export limit.");
        destination.Write(bytes);

        static object Header(Snapshot snapshot)
        {
            var report=snapshot.Report;
            return new
            {
                snapshot.ArchiveSha256,report.EvidenceSha256,report.Period,report.ReviewAsOfUtc,
                report.Metrics[0].Environment,report.Metrics[0].Portfolio,
                report.KnownReviewedCount,report.KnownRejectedCount,report.UnavailableReviewCount,
                report.ReviewedCount,report.RejectedCount,report.SourceAuthenticityVerified,
                report.ReviewerAuthenticated,report.LessonValidated,report.DeploymentAuthorized
            };
        }
    }

    public static Snapshot Read(Stream input,string? expectedArchiveSha256=null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(expectedArchiveSha256 is not null&&!Digest(expectedArchiveSha256))
            throw new ArgumentException("Invalid fictional archive identity.",nameof(expectedArchiveSha256));
        using var buffer=new MemoryStream();
        var chunk=new byte[8192];
        int count;
        while((count=input.Read(chunk,0,chunk.Length))!=0)
        {
            if(buffer.Length+count>MaxBytes)
                throw new InvalidDataException("Fictional report exceeds archive limit.");
            buffer.Write(chunk,0,count);
        }
        var bytes=buffer.ToArray();
        var identity=Convert.ToHexString(SHA256.HashData(bytes));
        if(expectedArchiveSha256 is not null&&identity!=expectedArchiveSha256)
            throw new InvalidDataException("Fictional report does not match the requested archive identity.");
        try
        {
            var envelope=JsonSerializer.Deserialize<Envelope>(bytes);
            if(envelope is null||envelope.Schema!="RAC_SYNTHETIC_INCIDENT_LEARNING_REPORT_EXPORT_V1"||
                envelope.Scope!="SYNTHETIC_ONLY"||envelope.Report is null)
                throw new InvalidDataException("Unknown fictional report export.");
            var canonical=Validate(envelope.Report);
            if(!bytes.AsSpan().SequenceEqual(Learning.EncodeExport(canonical)))
                throw new InvalidDataException("Fictional report is not the canonical export.");
            return new(identity,canonical,bytes);
        }
        catch(JsonException ex)
        {
            throw new InvalidDataException("Unreadable fictional report export.",ex);
        }
    }

    public static void Write(Stream output,Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(snapshot);
        if(!output.CanWrite||!output.CanSeek||output.Length!=0||output.Position!=0)
            throw new ArgumentException("Use an empty fictional archive destination.",nameof(output));
        snapshot.WriteTo(output);
    }

    private static Learning.View Validate(Learning.View report)
    {
        if(report.Period is null||report.Period.StartInclusive==default||report.Metrics is null||
            report.Metrics.Count!=Source.Metrics.Count||report.Rows is null||report.Rows.Count>36600)
            throw new InvalidDataException("Incomplete fictional report.");
        var span=report.Period.EndExclusive.DayNumber-report.Period.StartInclusive.DayNumber;
        if(span is <1 or >366||report.ReviewAsOfUtc.Offset!=TimeSpan.Zero||
            report.ReviewAsOfUtc<new DateTimeOffset(report.Period.EndExclusive.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc)))
            throw new InvalidDataException("Invalid fictional report period or cutoff.");
        var metrics=report.Metrics.ToArray();
        var rows=report.Rows.ToArray();
        if(metrics.Any(x=>x is null)||rows.Any(x=>x is null))
            throw new InvalidDataException("Incomplete fictional report rows.");
        var environment=metrics[0].Environment;
        var portfolio=metrics[0].Portfolio;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!DemoPortfolio(portfolio))
            throw new InvalidDataException("Invalid fictional report scope.");
        for(int i=0;i<metrics.Length;i++)
        {
            var metric=metrics[i];
            if(metric.Environment!=environment||metric.Portfolio!=portfolio||metric.Period!=report.Period||
                metric.Metric!=Source.Metrics[i]||metric.Value is not decimal value||value<0||!Digest(metric.EvidenceSha256))
                throw new InvalidDataException("Invalid exported fictional metric.");
        }
        if(metrics[0].Value!=rows.Length)
            throw new InvalidDataException("Fictional event count differs from exported rows.");
        foreach(var row in rows)
        {
            if(!DemoEvent(row.EventId)||row.Date<report.Period.StartInclusive||row.Date>=report.Period.EndExclusive||
                row.StartSecond is <0 or >=86400||row.DeclaredCategory.HasValue&&!Enum.IsDefined(row.DeclaredCategory.Value))
                throw new InvalidDataException("Invalid exported fictional event.");
            bool missing=row.Status is "BINDING_UNDECLARED" or "REVIEW_UNAVAILABLE";
            if(missing)
            {
                if((row.Status=="BINDING_UNDECLARED")!=(!row.DeclaredCategory.HasValue)||
                    row.ReleaseCommit is not null||row.TestOutcome is not null||
                    row.ReviewDisposition is not null||row.ReceiptSha256 is not null)
                    throw new InvalidDataException("Inconsistent fictional missing review.");
            }
            else if(row.Status is not ("DECLARED_REVIEW_AVAILABLE" or "DECLARED_REVIEW_EXPIRED")||
                !row.DeclaredCategory.HasValue||!Release(row.ReleaseCommit)||!Digest(row.ReceiptSha256)||
                row.TestOutcome is not ("PASSED" or "FAILED")||row.ReviewDisposition is not ("REVIEWED" or "REJECTED"))
                throw new InvalidDataException("Invalid exported fictional review.");
        }
        if(rows.Select(x=>x.EventId).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
            !rows.SequenceEqual(rows.OrderBy(x=>x.Date).ThenBy(x=>x.EventId,StringComparer.Ordinal)))
            throw new InvalidDataException("Noncanonical fictional event ordering.");
        var digest=Learning.EvidenceDigest(environment,portfolio,report.Period,report.ReviewAsOfUtc,metrics,rows);
        if(digest!=report.EvidenceSha256)
            throw new InvalidDataException("Fictional report evidence digest differs from exported metadata.");
        return report with{Metrics=Array.AsReadOnly(metrics),Rows=Array.AsReadOnly(rows)};
    }

    private static bool DemoPortfolio(string? value)=>value is {Length:>5 and <=80}&&
        value.StartsWith("demo-",StringComparison.Ordinal)&&value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool DemoEvent(string? value)=>value is {Length:>5 and <=40}&&
        value.StartsWith("DEMO-",StringComparison.Ordinal)&&value.All(c=>c is >='A' and <='Z' or >='0' and <='9' or '-');
    private static bool Release(string? value)=>value is {Length:40}&&value.Any(c=>c!='0')&&
        value.All(c=>c is >='a' and <='f' or >='0' and <='9');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >='A' and <='F' or >='0' and <='9');
}