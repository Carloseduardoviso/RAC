using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Structural inventory of explicit fictional artifact metadata.
/// No files are opened, no content is interpreted, and no model is invoked.</summary>
public static class RacSyntheticMultimodalInventory
{
    public enum Kind { Document,Image,Chart }
    public sealed record Artifact(string Id,Kind Kind,string SourceId,int? Pages,int? Width,int? Height,int? ChartPoints);
    public sealed record Report(IReadOnlyList<Artifact> Artifacts,int DocumentCount,int ImageCount,int ChartCount,
        int TotalPages,long TotalPixels,int TotalChartPoints,string EvidenceSha256)
    {
        public bool CoverageComplete=>DocumentCount>0&&ImageCount>0&&ChartCount>0;
        public bool ContentInspected=>false;
        public bool InferenceExecuted=>false;
    }
    public static Report Inspect(string mode,IReadOnlyList<Artifact> artifacts)
    {
        if(mode!="SYNTHETIC_ONLY"||artifacts is null||artifacts.Count is <1 or >1000)
            throw new ArgumentException("Bounded fictional artifact metadata required.");
        var rows=artifacts.ToArray();
        if(rows.Any(a=>a is null||!DemoId(a.Id)||!DemoId(a.SourceId)||!ValidShape(a))||
            rows.Select(a=>a.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate fictional artifact declaration.");
        rows=rows.OrderBy(a=>a.Id,StringComparer.Ordinal).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_MULTIMODAL_INVENTORY_V1",Artifacts=rows})));
        return new(Array.AsReadOnly(rows),rows.Count(a=>a.Kind==Kind.Document),rows.Count(a=>a.Kind==Kind.Image),
            rows.Count(a=>a.Kind==Kind.Chart),rows.Sum(a=>a.Pages??0),
            rows.Sum(a=>(long)(a.Width??0)*(a.Height??0)),rows.Sum(a=>a.ChartPoints??0),digest);
    }
    private static bool ValidShape(Artifact a)=>a.Kind switch
    {
        Kind.Document=>a.Pages is >=1 and <=10000&&a.Width is null&&a.Height is null&&a.ChartPoints is null,
        Kind.Image=>a.Width is >=1 and <=16384&&a.Height is >=1 and <=16384&&a.Pages is null&&a.ChartPoints is null,
        Kind.Chart=>a.ChartPoints is >=1 and <=100000&&a.Pages is null&&a.Width is null&&a.Height is null,
        _=>false
    };
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
