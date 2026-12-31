using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using static RAC.Application.RacSyntheticExecutiveReport;
using Quality=RAC.Application.RacSyntheticBatchQualityReconciliation;
using Batch=RAC.Application.RacSyntheticValidatedBatch;
using Registry=RAC.Application.RacSyntheticDataContractRegistry.Registry;
using Contract=RAC.Application.RacSyntheticDataContractComparison.Contract;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Projects exact-version validated fictional batch counts into read-only reports.
/// Counts describe declarations only, not verified content or execution of any disposition.</summary>
public static class RacSyntheticBatchQualityReportSource
{
    private const string FixtureSchema="RAC_SYNTHETIC_VALIDATED_BATCH_FIXTURE_V1";
    private const int MaxFixtureBytes=8*1024*1024;
    private static readonly JsonSerializerOptions FixtureOptions=new()
    {
        PropertyNameCaseInsensitive=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true,
        MaxDepth=32
    };
    private sealed record Envelope(string Schema,string Mode,string Environment,string Portfolio,Window Window,
        string RegistrySha256,IReadOnlyList<Contract> Contracts,string ContractId,int Version,Quality.Request Request,
        IReadOnlyList<Batch.InputRow> Input,IReadOnlyList<Quality.AcceptedRow> Accepted,
        IReadOnlyList<Quality.QuarantineReceipt> Quarantine);
    public sealed record FixtureResult(Batch.Result Batch,IReadOnlyList<Source> Metrics);

    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Operations,"demo-batch-expected-rows","COUNT"),
        new(Category.Operations,"demo-batch-input-rows","COUNT"),
        new(Category.Operations,"demo-batch-retained-rows","COUNT"),
        new(Category.Operations,"demo-batch-duplicate-rows","COUNT"),
        new(Category.Operations,"demo-batch-quarantine-receipts","COUNT")
    });

    public static IReadOnlyList<Source> Build(string mode,string environment,string portfolio,Window window,
        Registry registry,string contractId,int version,Quality.Request request,IReadOnlyList<Batch.InputRow> input,
        IReadOnlyList<Quality.AcceptedRow> accepted,IReadOnlyList<Quality.QuarantineReceipt> quarantine)
    {
        ValidateScope(environment,portfolio,window);
        var report=Batch.Evaluate(mode,registry,contractId,version,request,input,accepted,quarantine);
        return Project(environment,portfolio,window,report);
    }

    /// <summary>Manually selected local fixture stream. Reads once, never writes or
    /// takes ownership. Returns aggregate result and existing report metrics only.</summary>
    public static FixtureResult BuildFromFixture(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(!input.CanRead)throw new ArgumentException("Readable fictional fixture required.");
        using var buffer=new MemoryStream();
        byte[] chunk=new byte[8192];
        int count;
        while((count=input.Read(chunk,0,chunk.Length))!=0)
        {
            if(buffer.Length+count>MaxFixtureBytes)throw new InvalidDataException("Fictional fixture exceeds the size limit.");
            buffer.Write(chunk,0,count);
        }
        try
        {
            using var document=JsonDocument.Parse(buffer.ToArray(),new JsonDocumentOptions{MaxDepth=32});
            RequireUniqueProperties(document.RootElement);
            var envelope=document.RootElement.Deserialize<Envelope>(FixtureOptions);
            if(envelope is null||envelope.Schema!=FixtureSchema||envelope.Mode!="SYNTHETIC_ONLY")
                throw new InvalidDataException("Unknown or incomplete fictional fixture.");
            ValidateScope(envelope.Environment,envelope.Portfolio,envelope.Window);
            var registry=RacSyntheticDataContractRegistry.Build(envelope.Mode,envelope.Contracts);
            if(registry.EvidenceSha256!=envelope.RegistrySha256)
                throw new InvalidDataException("Fictional fixture registry identity mismatch.");
            var report=Batch.Evaluate(envelope.Mode,registry,envelope.ContractId,envelope.Version,envelope.Request,
                envelope.Input,envelope.Accepted,envelope.Quarantine);
            return new(report,Project(envelope.Environment,envelope.Portfolio,envelope.Window,report));
        }
        catch(JsonException ex)
        {
            throw new InvalidDataException("Unreadable fictional fixture.",ex);
        }
        catch(ArgumentException ex)
        {
            throw new InvalidDataException("Invalid fictional fixture declarations.",ex);
        }
    }

    private static void RequireUniqueProperties(JsonElement element)
    {
        if(element.ValueKind==JsonValueKind.Object)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var property in element.EnumerateObject())
            {
                if(!seen.Add(property.Name))throw new InvalidDataException("Duplicate fictional fixture member.");
                RequireUniqueProperties(property.Value);
            }
        }
        else if(element.ValueKind==JsonValueKind.Array)
        {
            foreach(var item in element.EnumerateArray())RequireUniqueProperties(item);
        }
    }

    private static void ValidateScope(string environment,string portfolio,Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366)
            throw new ArgumentException("Invalid fictional batch reporting window.");
    }

    private static IReadOnlyList<Source> Project(string environment,string portfolio,Window window,Batch.Result report)
    {
        decimal?[] values=[report.ExpectedSourceCount,report.InputCount,report.RetainedCount,
            report.DuplicateCount,report.QuarantinedCount];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_VALIDATED_BATCH_REPORT_SOURCE_V2",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=report.EvidenceSha256
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}