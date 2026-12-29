using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Structural coverage report for declared fictional source metadata.
/// No claims, actual source retrieval, political assessment, or trading decisions.</summary>
public static class RacSyntheticContextSourceInventory
{
    public enum Category { Political,Geopolitical,Regulatory }
    public sealed record Source(string Id,Category Category,string PublisherId,DateOnly PublishedOn,
        DateOnly ObservedOn,string? ContentSha256);
    public sealed record CategoryRow(Category Category,int SourceCount,int WithDeclaredDigest);
    public sealed record Report(IReadOnlyList<Source> Sources,IReadOnlyList<CategoryRow> Categories,string EvidenceSha256)
    {
        public bool CoverageComplete=>Categories.All(c=>c.WithDeclaredDigest>0);
        public bool AuthenticityVerified=>false;
        public bool RiskAssessed=>false;
        public bool TradingAuthorized=>false;
    }
    public static Report Inspect(string mode,DateOnly asOf,IReadOnlyList<Source> sources)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||sources is null||sources.Count is <1 or >1000)
            throw new ArgumentException("Bounded fictional declarations required.");
        var rows=sources.ToArray();
        if(rows.Any(s=>s is null||!DemoId(s.Id)||!DemoId(s.PublisherId)||!Enum.IsDefined(s.Category)||
            s.PublishedOn==default||s.PublishedOn>s.ObservedOn||s.ObservedOn>asOf||
            (s.ContentSha256 is not null&&!ValidDigest(s.ContentSha256)))||
            rows.Select(s=>s.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate fictional source metadata.");
        rows=rows.OrderBy(s=>s.Id,StringComparer.Ordinal).ToArray();
        var categories=Enum.GetValues<Category>().Select(c=>new CategoryRow(c,
            rows.Count(s=>s.Category==c),rows.Count(s=>s.Category==c&&s.ContentSha256 is not null))).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_CONTEXT_SOURCE_INVENTORY_V1",AsOf=asOf,Sources=rows})));
        return new(Array.AsReadOnly(rows),Array.AsReadOnly(categories),digest);
    }
    private static bool ValidDigest(string s)=>s.Length==64&&s.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
