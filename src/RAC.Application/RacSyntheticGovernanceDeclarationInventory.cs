using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>
/// Read-only inventory of fictional governance declarations for a manual document review.
/// Never interprets a level as a permission, activates an agent, selects a current policy or enforces access.
/// </summary>
public static class RacSyntheticGovernanceDeclarationInventory
{
    public sealed record Declaration(string Id,int Version,int Level,string AgentId,string DepartmentId,
        string PortfolioId,string Environment,string ActionReference,DateOnly RecordedOn,
        DateOnly? ExpiresOn,DateOnly? RevokedOn);
    public sealed record LevelRow(int Level,string Label,int DeclarationCount);
    public sealed record Row(Declaration Declaration,string DateStatus);
    public sealed record Report(IReadOnlyList<Row> Rows,IReadOnlyList<LevelRow> Levels,
        IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool AccessAuthorized=>false;
        public bool LevelChanged=>false;
        public bool TradingAuthorized=>false;
        public bool PolicyEnforced=>false;
        public bool RevocationExecuted=>false;
        public bool IdentityVerified=>false;
    }

    private static readonly string[] Labels=["OBSERVATION_DECLARED","ASSISTANCE_DECLARED",
        "HUMAN_REVIEW_DECLARED","PAPER_LABEL_DECLARED","LIMITED_ACTION_LABEL_DECLARED","ORGANIZATION_LABEL_DECLARED"];

    public static Report Inspect(string mode,DateOnly asOf,IReadOnlyList<Declaration> records)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||records is null||records.Count>1000)
            throw new ArgumentException("Bounded fictional declarations required.");
        var rows=records.ToArray();
        if(rows.Any(x=>x is null||!Demo(x.Id)||x.Version is <1 or >1000000||x.Level is <0 or >5||
           !Demo(x.AgentId)||!Demo(x.DepartmentId)||!Demo(x.PortfolioId)||!Demo(x.ActionReference)||
           x.Environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||x.RecordedOn==default||
           (x.ExpiresOn is DateOnly expiry&&expiry<x.RecordedOn)||
           (x.RevokedOn is DateOnly revoked&&revoked<x.RecordedOn))||
           rows.Select(x=>(x.Id,x.Version)).Distinct().Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate fictional declaration.");
        rows=rows.OrderBy(x=>x.Id,StringComparer.Ordinal).ThenBy(x=>x.Version).ToArray();
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var group in rows.GroupBy(x=>x.Id,StringComparer.Ordinal))
        {
            var history=group.ToArray();
            if(history.Where((x,i)=>x.Version!=i+1).Any()) findings.Add("VERSION_GAP:"+group.Key);
            if(history.Skip(1).Where((x,i)=>x.RecordedOn<history[i].RecordedOn).Any())
                findings.Add("DATE_ORDER:"+group.Key);
        }
        var results=rows.Select(x=>new Row(x,
            x.RecordedOn>asOf?"FUTURE_RECORD":
            x.RevokedOn is DateOnly revoked&&revoked<=asOf?"REVOCATION_DECLARED":
            x.ExpiresOn is null?"EXPIRY_NOT_DECLARED":
            x.ExpiresOn<=asOf?"EXPIRY_DATE_REACHED":"DATE_RANGE_DECLARED")).ToArray();
        var levels=Labels.Select((label,i)=>new LevelRow(i,label,rows.Count(x=>x.Level==i))).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_GOVERNANCE_DECLARATION_V1",AsOf=asOf,Records=rows})));
        return new(Array.AsReadOnly(results),Array.AsReadOnly(levels),Array.AsReadOnly(findings.ToArray()),digest);
    }

    private static bool Demo(string? x)=>x is {Length:>5 and <=80}&&x.StartsWith("demo-",StringComparison.Ordinal)&&
        x.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
