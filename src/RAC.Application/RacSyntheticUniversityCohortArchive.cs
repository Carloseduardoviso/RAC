using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Review=RAC.Application.RacSyntheticUniversityCohortReview;

namespace RAC.Application;

/// <summary>Canonical versioned aggregate report; no member details, practice or certification.</summary>
public static class RacSyntheticUniversityCohortArchive
{
    private const int MaxBytes=256*1024;
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web)
        {WriteIndented=true,NewLine="\n"};
    private static readonly UTF8Encoding Utf8=new(false,true);
    private sealed record Envelope(int SchemaVersion,DateTimeOffset AsOf,Review.Report Report);

    public sealed class Snapshot
    {
        private readonly byte[] bytes;
        internal Snapshot(string identity,DateTimeOffset asOf,Review.Report report,byte[] canonical)
            {ArchiveSha256=identity;AsOf=asOf;Report=report;bytes=canonical;}
        public string ArchiveSha256 {get;}
        public DateTimeOffset AsOf {get;}
        public Review.Report Report {get;}
        internal void WriteTo(Stream destination)=>destination.Write(bytes);
    }

    public static void ExportJson(Stream destination,DateTimeOffset asOf,IReadOnlyList<Review.Member> cohort)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite)throw new ArgumentException("Writable report destination required.");
        var cutoff=asOf.ToUniversalTime();
        var report=Review.Evaluate(cutoff,cohort);
        destination.Write(Encode(cutoff,report));
    }

    public static Snapshot Read(Stream input,string? expectedArchiveSha256=null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(expectedArchiveSha256 is not null&&!IsDigest(expectedArchiveSha256))
            throw new ArgumentException("Invalid fictional report identity.",nameof(expectedArchiveSha256));
        using var buffer=new MemoryStream();
        var chunk=new byte[8192];
        int count;
        while((count=input.Read(chunk,0,chunk.Length))!=0)
        {
            if(buffer.Length+count>MaxBytes)throw new InvalidDataException("Fictional report exceeds archive limit.");
            buffer.Write(chunk,0,count);
        }
        var bytes=buffer.ToArray();
        try
        {
            // Accept the previous CLI's single trailing newline and platform line endings
            // (or UTF-8 BOM), but store one deterministic representation.
            var text=Utf8.GetString(bytes);
            if(text.StartsWith('\uFEFF'))text=text[1..];
            text=text.Replace("\r\n","\n",StringComparison.Ordinal);
            if(text.EndsWith('\n'))text=text[..^1];
            var envelope=JsonSerializer.Deserialize<Envelope>(text,Options);
            if(envelope is null||envelope.SchemaVersion!=1||envelope.AsOf==default||
                envelope.AsOf.Offset!=TimeSpan.Zero||envelope.Report is null)
                throw new InvalidDataException("Unknown fictional report version or cutoff.");
            var report=Validate(envelope.Report);
            var canonical=Encode(envelope.AsOf,report);
            if(!Utf8.GetBytes(text).AsSpan().SequenceEqual(canonical))
                throw new InvalidDataException("Fictional report is not a canonical cohort export.");
            var identity=Convert.ToHexString(SHA256.HashData(canonical));
            if(expectedArchiveSha256 is not null&&
                (identity!=expectedArchiveSha256||!bytes.AsSpan().SequenceEqual(canonical)))
                throw new InvalidDataException("Stored fictional report differs from requested archive identity.");
            return new(identity,envelope.AsOf,report,canonical);
        }
        catch(JsonException ex){throw new InvalidDataException("Unreadable fictional cohort report.",ex);}
        catch(DecoderFallbackException ex){throw new InvalidDataException("Invalid fictional report encoding.",ex);}
    }

    public static void Write(Stream output,Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(output);ArgumentNullException.ThrowIfNull(snapshot);
        if(!output.CanWrite||output.CanSeek&&(output.Position!=0||output.Length!=0))
            throw new ArgumentException("Use an empty fictional report destination.",nameof(output));
        snapshot.WriteTo(output);
    }

    private static byte[] Encode(DateTimeOffset cutoff,Review.Report report)=>
        JsonSerializer.SerializeToUtf8Bytes(new Envelope(1,cutoff,report),Options);

    private static Review.Report Validate(Review.Report report)
    {
        if(report.MemberCount is <1 or >32||report.CurriculumMemberCount<0||
            report.CurriculumMemberCount>report.MemberCount||report.UnknownCurriculumMembers!=
                report.MemberCount-report.CurriculumMemberCount||report.Modules is null||
            report.Modules.Count>1000||report.Status is not ("CURRICULUM_SCOPE_INCOMPLETE" or
                "REVIEW_AND_RETRAINING_RECOMMENDED" or "RECENT_DECLARATIONS_UNVERIFIED")||
            (report.UnknownCurriculumMembers>0)!=(report.Status=="CURRICULUM_SCOPE_INCOMPLETE"))
            throw new InvalidDataException("Invalid fictional cohort summary.");

        var rows=report.Modules.ToArray();
        foreach(var row in rows)
        {
            if(row is null||!ModuleId(row.ModuleId)||row.RequiredMembers<1||
                row.RequiredMembers>report.CurriculumMemberCount||
                !Bounded(row.CatalogCoveredMembers,row.RequiredMembers)||
                !Bounded(row.NoDeclarations,row.RequiredMembers)||
                !Bounded(row.RecentUnverified,row.RequiredMembers)||
                !Bounded(row.StaleDeclarations,row.RequiredMembers)||
                !Bounded(row.ReviewRecommended,row.RequiredMembers)||
                row.NoDeclarations+row.RecentUnverified+row.StaleDeclarations+row.ReviewRecommended!=row.RequiredMembers)
                throw new InvalidDataException("Inconsistent fictional module coverage.");
        }
        if((rows.Length==0)!=(report.CurriculumMemberCount==0)||
            rows.Select(x=>x.ModuleId).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
            !rows.SequenceEqual(rows.OrderBy(x=>x.ModuleId,StringComparer.Ordinal))||
            rows.Sum(x=>x.RequiredMembers)!=report.TotalRequiredModuleAssignments||
            report.Status=="RECENT_DECLARATIONS_UNVERIFIED"&&
                rows.Any(x=>x.RecentUnverified!=x.RequiredMembers||x.CatalogCoveredMembers!=x.RequiredMembers))
            throw new InvalidDataException("Inconsistent fictional cohort assignments.");
        return report with {Modules=Array.AsReadOnly(rows)};
    }

    private static bool Bounded(int value,int maximum)=>value>=0&&value<=maximum;
    private static bool ModuleId(string? value)=>value is {Length:>1 and <=80}&&value[0] is >='A' and <='Z'&&
        value.All(c=>c is >='A' and <='Z' or >='0' and <='9' or '_');
    private static bool IsDigest(string value)=>value.Length==64&&value.All(c=>c is >='A' and <='F' or >='0' and <='9');
}