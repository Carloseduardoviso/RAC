using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Counts fictional reference declarations by subject.
/// Not an interpretation of law, validation of citations or compliance engine.</summary>
public static class RacSyntheticComplianceReferenceInventory
{
    public enum Category { Securities,Banking,Exchange,Tax,Privacy,Brokerage,Licensing,International }
    public sealed record Reference(Category Category,string ReferenceId,int Version,DateOnly PublishedOn,
        DateOnly? ReviewedOn,string? Digest);
    public sealed record CategoryRow(Category Category,int ReferencesAvailable,int WithDigest,int ReviewDeclared,int FuturePublication);
    public sealed record Report(IReadOnlyList<CategoryRow> Categories,string EvidenceSha256)
    {
        public bool ComplianceVerified=>false;
        public bool LegalApplicabilityDetermined=>false;
        public bool TradingAuthorized=>false;
        public bool OfficialSourceVerified=>false;
    }

    public static Report Inspect(string mode,DateOnly asOf,IReadOnlyList<Reference> references)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||references is null||references.Count>1000)
            throw new ArgumentException("Bounded fictional references required.");
        var rows=references.ToArray();
        if(rows.Any(x=>x is null||!Enum.IsDefined(x.Category)||!Demo(x.ReferenceId)||
            x.Version is <1 or >1000000||x.PublishedOn==default||
            (x.ReviewedOn is DateOnly review&&review<x.PublishedOn)||
            (x.Digest is not null&&!ValidDigest(x.Digest)))||
            rows.Select(x=>(x.Category,x.ReferenceId,x.Version)).Distinct().Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate fictional reference.");
        rows=rows.OrderBy(x=>x.Category).ThenBy(x=>x.ReferenceId,StringComparer.Ordinal).ThenBy(x=>x.Version).ToArray();
        var categories=Enum.GetValues<Category>().Select(c=>
        {
            var scope=rows.Where(x=>x.Category==c).ToArray();
            var known=scope.Where(x=>x.PublishedOn<=asOf).ToArray();
            return new CategoryRow(c,known.Length,known.Count(x=>x.Digest is not null),
                known.Count(x=>x.ReviewedOn is DateOnly review&&review<=asOf),scope.Length-known.Length);
        }).ToArray();
        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_COMPLIANCE_REFERENCE_INVENTORY_V1",AsOf=asOf,References=rows})));
        return new(Array.AsReadOnly(categories),hash);
    }
    private static bool Demo(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    private static bool ValidDigest(string? s)=>s is {Length:64}&&s.Any(c=>c!='0')&&
        s.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
