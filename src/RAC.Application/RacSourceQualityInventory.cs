using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Metadata declarations only. No source, licence or currency quote is authenticated.
public sealed record RacSourceQualityDeclaration(string SourceId,string EvidenceSha256,
    DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,bool? Provenance,bool? Independent,bool? Transparent,
    bool? Reproducible,bool ConflictDisclosed,bool? Available,bool? Consistent,bool? LicenseDeclared,bool? Relevant,
    long? CostMinorUnits,string? CostCurrency);

public sealed record RacSourceQualityRow(string SourceId,string Category,string Status,int KnownDeclarationCount,
    int HistoricalAdverseCount,int? RubricScore,int? UnknownRubricCriteria,long? DeclaredCostMinorUnits,
    string? DeclaredCostCurrency);

public sealed record RacSourceQualityInventorySnapshot(DateTimeOffset AsOfUtc,TimeSpan MaxEvidenceAge,
    IReadOnlyList<RacSourceQualityRow> Sources,string EvidenceSha256)
{
    public bool SourceVerified=>false;
    public bool LicenseVerified=>false;
    public bool IndependentReviewVerified=>false;
    public bool AcquisitionAuthorized=>false;
    public bool TradingAuthorized=>false;
    public bool QuarantineApplied=>false;
}

/// <summary>
/// Point-in-time consultative inventory of the existing discovery-only source
/// catalogue (21.18/19). The rubric is never an acquisition or trading gate.
/// Quarantine means human review required; no source control is changed.
/// </summary>
public static class RacSourceQualityInventory
{
    private const int MaxRows=10000;
    private const long MaxDeclaredCostMinorUnits=1_000_000_000_000;

    public static RacSourceQualityInventorySnapshot Build(IReadOnlyList<RacSourceQualityDeclaration> declarations,
        DateTimeOffset asOf,TimeSpan maxEvidenceAge)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        if(asOf==default||declarations.Count>MaxRows||declarations.Any(x=>x is null)||
            maxEvidenceAge<=TimeSpan.Zero||maxEvidenceAge>TimeSpan.FromDays(365))
            throw new ArgumentException("Invalid source quality inventory boundary.");
        asOf=asOf.ToUniversalTime();
        var catalogue=FinancialSourceCatalog.Sources.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        var ids=catalogue.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
        // No future declarations (even malformed future payloads) can disturb
        // historical content; integrity and timestamp checks apply when known.
        var known=declarations.Where(x=>x.AvailableUtc<=asOf).Select(x=>x with
        {
            ObservedUtc=x.ObservedUtc.ToUniversalTime(),AvailableUtc=x.AvailableUtc.ToUniversalTime()
        }).ToArray();
        foreach(var row in known)Validate(row,ids);
        var canonical=known.Distinct().OrderBy(x=>x.SourceId,StringComparer.Ordinal)
            .ThenBy(x=>x.ObservedUtc).ThenBy(x=>x.AvailableUtc).ThenBy(x=>x.EvidenceSha256,StringComparer.Ordinal)
            .ThenBy(x=>x.Provenance).ThenBy(x=>x.Independent).ThenBy(x=>x.Transparent).ThenBy(x=>x.Reproducible)
            .ThenBy(x=>x.ConflictDisclosed).ThenBy(x=>x.Available).ThenBy(x=>x.Consistent)
            .ThenBy(x=>x.LicenseDeclared).ThenBy(x=>x.Relevant).ThenBy(x=>x.CostMinorUnits)
            .ThenBy(x=>x.CostCurrency,StringComparer.Ordinal).ToArray();
        var grouped=canonical.ToLookup(x=>x.SourceId,StringComparer.Ordinal);
        var rows=new List<RacSourceQualityRow>(catalogue.Length);
        foreach(var source in catalogue)
        {
            var items=grouped[source.Id].ToArray();
            var adverse=items.Count(Adverse);
            RacSourceQualityRow Blocked(string status)=>new(source.Id,source.Category,status,items.Length,adverse,
                null,null,null,null);
            if(items.Length==0){rows.Add(Blocked("MISSING_DECLARATION"));continue;}
            // The same observation time must not admit two competing
            // declarations. A later delivery or positive row cannot choose
            // between conflicting claims; no fallback to an older record.
            if(items.GroupBy(x=>x.ObservedUtc).Any(g=>g.Count()!=1))
            {
                rows.Add(Blocked("AMBIGUOUS_DECLARATIONS"));continue;
            }
            var latest=items[^1];
            if(asOf-latest.ObservedUtc>maxEvidenceAge)
            {
                rows.Add(Blocked("STALE_DECLARATION"));continue;
            }
            // Current is derived from the declared observation age, NOT proof
            // the source is operating or its content is accurate or current.
            var rubric=ResearchSourceReliability.Evaluate(new(latest.Provenance,true,latest.Independent,
                latest.Transparent,latest.Reproducible,latest.ConflictDisclosed));
            var status=adverse>0?"QUARANTINE_REVIEW_REQUIRED":
                rubric.UnknownCriteria>0||latest.Available is null||latest.Consistent is null||
                latest.LicenseDeclared is null||latest.Relevant is null||latest.CostMinorUnits is null
                    ?"INSUFFICIENT_DECLARATIONS":
                rubric.Status!="REVIEW_CANDIDATE"?"QUARANTINE_REVIEW_REQUIRED":
                latest.CostMinorUnits>0?"DECLARED_COST_REVIEW_REQUIRED":"HUMAN_REVIEW_ONLY";
            rows.Add(new(source.Id,source.Category,status,items.Length,adverse,rubric.Score,rubric.UnknownCriteria,
                latest.CostMinorUnits,latest.CostCurrency));
        }
        // Preserve every known declaration, including negatives/conflicts,
        // and bind the exact catalogue rather than publishing selected sources.
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SOURCE_QUALITY_INVENTORY_V1",AsOfUtc=asOf,MaxEvidenceAgeTicks=maxEvidenceAge.Ticks,
            Catalogue=catalogue.Select(x=>new {x.Id,x.Name,x.HomePage,x.Category}),KnownDeclarations=canonical
        })));
        return new(asOf,maxEvidenceAge,rows.AsReadOnly(),digest);
    }

    private static bool Adverse(RacSourceQualityDeclaration x)=>x.Provenance==false||x.Independent==false||
        x.Transparent==false||x.Reproducible==false||!x.ConflictDisclosed||x.Available==false||
        x.Consistent==false||x.LicenseDeclared==false||x.Relevant==false;

    private static void Validate(RacSourceQualityDeclaration row,HashSet<string> ids)
    {
        if(row.SourceId is null||!ids.Contains(row.SourceId)||
            row.EvidenceSha256 is not {Length:64}||row.EvidenceSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'A' and <= 'F'))||
            row.ObservedUtc==default||row.AvailableUtc==default||row.ObservedUtc>row.AvailableUtc||
            row.CostMinorUnits is <0 or >MaxDeclaredCostMinorUnits||
            (row.CostMinorUnits is null)!=(row.CostCurrency is null)||
            row.CostCurrency is not (null or "BRL" or "USD"))
            throw new ArgumentException("Invalid declared source quality metadata.");
    }
}
