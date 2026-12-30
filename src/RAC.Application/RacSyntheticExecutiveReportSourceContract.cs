using System.Globalization;
using System.Text.Json;
using static RAC.Application.RacSyntheticDataContractComparison;
using Executive=RAC.Application.RacSyntheticExecutiveReport;
using Reconciliation=RAC.Application.RacSyntheticExecutiveReportReconciliation;
using Series=RAC.Application.RacSyntheticExecutiveReportSeries;

namespace RAC.Application;

/// <summary>Versioned document input to the existing fictional executive report reconciliation.
/// The portal demonstration consumes the same contract. No external sources or real data.</summary>
public static class RacSyntheticExecutiveReportSourceContract
{
    private const string ContractId="demo-executive-source";
    public const int Version=1;
    private static readonly RacSyntheticDataContractRegistry.Registry Registry=
        RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[
            new(ContractId,Version,[
                new("demo-environment",FieldType.Text,true,false,30),
                new("demo-portfolio",FieldType.Text,true,false,80),
                new("demo-start",FieldType.Date,true,false,null),
                new("demo-end",FieldType.Date,true,false,null),
                new("demo-category",FieldType.Text,true,false,30),
                new("demo-metric",FieldType.Text,true,false,80),
                new("demo-unit",FieldType.Text,true,false,16),
                new("demo-value",FieldType.Decimal,true,true,null),
                new("demo-evidence",FieldType.Text,true,false,64)])]);

    public static Reconciliation.Result Build(Series.Request request,int version,JsonElement primary,JsonElement review)
    {
        ArgumentNullException.ThrowIfNull(request);
        if(request.Mode!="SYNTHETIC_ONLY"||Registry.Find(ContractId,version) is null)
            throw new ArgumentException("Unknown fictional report source contract.");
        return Reconciliation.Build(request,Read(primary,version),Read(review,version));
    }

    internal static JsonElement Encode(IReadOnlyList<Reconciliation.SourceRow> rows)=>
        JsonSerializer.SerializeToElement(rows.Select(x=>new Dictionary<string,object?>
        {
            ["demo-environment"]=x.Environment,["demo-portfolio"]=x.Portfolio,
            ["demo-start"]=x.Period.StartInclusive,["demo-end"]=x.Period.EndExclusive,
            ["demo-category"]=x.Metric.Category.ToString(),["demo-metric"]=x.Metric.Name,
            ["demo-unit"]=x.Metric.Unit,["demo-value"]=x.Value,["demo-evidence"]=x.EvidenceSha256
        }).ToArray());

    private static IReadOnlyList<Reconciliation.SourceRow> Read(JsonElement document,int version)
    {
        if(document.ValueKind!=JsonValueKind.Array||document.GetArrayLength()>10_000)
            throw new ArgumentException("Invalid fictional report source list.");
        var rows=new List<Reconciliation.SourceRow>();
        foreach(var item in document.EnumerateArray())
        {
            var validated=RacSyntheticDataRecordValidation.Validate("SYNTHETIC_ONLY",Registry,ContractId,version,item);
            if(!validated.Valid)throw new ArgumentException("Record does not match the fictional report source contract.");
            string Text(string field)=>item.GetProperty(field).GetString()!;
            DateOnly Date(string field)=>DateOnly.ParseExact(Text(field),"yyyy-MM-dd",CultureInfo.InvariantCulture);
            var categoryText=Text("demo-category");
            if(!Enum.TryParse<Executive.Category>(categoryText,out var category)||
                !Enum.IsDefined(category)||category.ToString()!=categoryText)
                throw new ArgumentException("Unknown fictional report category.");
            var value=item.GetProperty("demo-value");
            rows.Add(new(Text("demo-environment"),Text("demo-portfolio"),
                new(Date("demo-start"),Date("demo-end")),
                new(category,Text("demo-metric"),Text("demo-unit")),
                value.ValueKind==JsonValueKind.Null?null:value.GetDecimal(),Text("demo-evidence")));
        }
        return rows.AsReadOnly();
    }
}
