using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Read-only inventory of fictional model version and resource declarations.
/// Does not measure, verify license terms, execute, rank, select, or load models.</summary>
public static class RacSyntheticModelMetadataComparison
{
    public sealed record Candidate(string Id,int Version,string? LicenseId,string? LicenseSha256,
        long? DeclaredRamMiB,long? DeclaredVramMiB);
    public sealed record Report(IReadOnlyList<Candidate> Rows,int LicenseReferences,int RamDeclarations,
        int VramDeclarations,string EvidenceSha256)
    {
        public bool LicenseVerified=>false;
        public bool ModelExecuted=>false;
        public bool SelectionAuthorized=>false;
    }
    public static Report Compare(string mode,IReadOnlyList<Candidate> candidates)
    {
        if(mode!="SYNTHETIC_ONLY"||candidates is null||candidates.Count is <1 or >100)
            throw new ArgumentException("Bounded fictional model declarations required.");
        var rows=candidates.ToArray();
        if(rows.Any(c=>c is null||!DemoId(c.Id)||c.Version is <1 or >1000000||
            (c.LicenseId is null)!=(c.LicenseSha256 is null)||
            (c.LicenseId is not null&&(!DemoId(c.LicenseId)||!Digest(c.LicenseSha256!)))||
            c.DeclaredRamMiB is <1 or >10000000L||c.DeclaredVramMiB is <0 or >10000000L)||
            rows.Select(c=>(c.Id,c.Version)).Distinct().Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate fictional model declaration.");
        rows=rows.OrderBy(c=>c.Id,StringComparer.Ordinal).ThenBy(c=>c.Version).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_MODEL_METADATA_V1",Candidates=rows})));
        return new(Array.AsReadOnly(rows),rows.Count(c=>c.LicenseId is not null),
            rows.Count(c=>c.DeclaredRamMiB.HasValue),rows.Count(c=>c.DeclaredVramMiB.HasValue),digest);
    }
    private static bool Digest(string s)=>s.Length==64&&s.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
