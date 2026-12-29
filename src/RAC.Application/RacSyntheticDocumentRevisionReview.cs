using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Read-only comparison of small fictional document declarations.
/// Preserves competing values, provenance and declared validation without merging or changing records.</summary>
public static class RacSyntheticDocumentRevisionReview
{
    public sealed record Entry(string Id,string Topic,int Version,string Value,string SourceId,bool DeclaredValidated);
    public sealed record ValueGroup(string Value,IReadOnlyList<Entry> Evidence);
    public sealed record RevisionGroup(string Topic,int Version,string Status,IReadOnlyList<ValueGroup> Values);
    public sealed record Report(IReadOnlyList<RevisionGroup> Groups,string EvidenceSha256)
    {
        public bool RecordsModified=>false;
        public bool IndependentValidationVerified=>false;
    }
    public static Report Review(string mode,IReadOnlyList<Entry> entries)
    {
        if(mode!="SYNTHETIC_ONLY"||entries is null||entries.Count is <1 or >1000)
            throw new ArgumentException("Bounded fictional document declarations required.");
        var rows=entries.ToArray();
        if(rows.Any(e=>e is null||!DemoId(e.Id)||!DemoId(e.Topic)||!DemoId(e.Value)||!DemoId(e.SourceId)||
            e.Version is <1 or >1000000)||rows.Select(e=>e.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate fictional evidence declaration.");
        rows=rows.OrderBy(e=>e.Id,StringComparer.Ordinal).ToArray();
        var groups=rows.GroupBy(e=>(e.Topic,e.Version)).OrderBy(g=>g.Key.Topic,StringComparer.Ordinal)
            .ThenBy(g=>g.Key.Version).Select(g=>
        {
            var values=g.GroupBy(e=>e.Value,StringComparer.Ordinal).OrderBy(v=>v.Key,StringComparer.Ordinal)
                .Select(v=>new ValueGroup(v.Key,Array.AsReadOnly(v.ToArray()))).ToArray();
            string status=values.Length>1?"CONFLICTING_VALUES":g.Count()>1?"REPEATED_VALUE":"SINGLE_VALUE";
            return new RevisionGroup(g.Key.Topic,g.Key.Version,status,Array.AsReadOnly(values));
        }).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_DOCUMENT_REVISION_V1",Entries=rows})));
        return new(Array.AsReadOnly(groups),digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
