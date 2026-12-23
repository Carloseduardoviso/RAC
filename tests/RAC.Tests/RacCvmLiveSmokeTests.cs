using System.Text.Json;
using RAC.Infrastructure;
using Xunit.Abstractions;

namespace RAC.Tests;

public sealed class RacCvmLiveFactAttribute : FactAttribute
{
    public RacCvmLiveFactAttribute()
    {
        if(!RacCvmLiveSmoke.IsOptedIn(Environment.GetEnvironmentVariable(RacCvmLiveSmoke.Variable)))
            Skip="Explicit single-read CVM public metadata consent required.";
    }
}

public sealed class RacCvmLiveSmokeTests(ITestOutputHelper output)
{
    [RacCvmLiveFact]
    public async Task One_public_issuer_registry_read_reports_only_aggregate_evidence()
    {
        // Runtime consent repeated in case discovery and execution environments differ.
        var consent=Environment.GetEnvironmentVariable(RacCvmLiveSmoke.Variable);
        var evidence=await RacCvmLiveSmoke.RunAsync(consent,async ct=>
        {
            using var reader=new CvmCompanyRegistryClient();
            return await reader.ReadAsync(ct);
        },CancellationToken.None);
        output.WriteLine(JsonSerializer.Serialize(evidence));
        Assert.True(evidence.Result=="ACCEPTED", "CVM smoke result: "+evidence.Result);
    }
}

// A report is deliberately a different type from the source snapshot; no
// companies, identifiers, individual statuses, names or source CSV/body.
internal sealed record RacCvmLiveEvidence(string Result,string SourceUrl,string Attribution,string License,
    DateTimeOffset? ArtifactLastModifiedUtc,DateTimeOffset? AvailableUtc,string? SourceEvidenceSha256,
    int? Total,int? Active,int? Cancelled,int? Other,string? FailureReason,
    int? RawRowCount,int? ExactDuplicateCount,string? SemanticEvidenceSha256,string? CsvSyntaxDetail=null)
{
    public bool ListingVerified=>false;
    public bool TradingAuthorized=>false;
}

internal static class RacCvmLiveSmoke
{
    internal const string Variable="RAC_CVM_LIVE_CHECK";
    internal const string Consent="PUBLIC_ISSUER_METADATA_ONLY";
    private const string Source="https://dados.cvm.gov.br/dados/CIA_ABERTA/CAD/DADOS/cad_cia_aberta.csv";

    internal static bool IsOptedIn(string? value)=>string.Equals(value,Consent,StringComparison.Ordinal);

    internal static async Task<RacCvmLiveEvidence> RunAsync(string? consent,
        Func<CancellationToken,Task<CvmCompanyRegistrySnapshot>> read,CancellationToken ct)
    {
        if(!IsOptedIn(consent))return Failure("NOT_RUN");
        ct.ThrowIfCancellationRequested();
        try
        {
            // Exactly one logical source request, no retries, no fallback.
            var snapshot=await read(ct);
            ct.ThrowIfCancellationRequested();
            if(snapshot is null||snapshot.SourceUrl!=Source||snapshot.Attribution!="CVM"||snapshot.License!="ODbL"||
                snapshot.ListingVerified||snapshot.TradingAuthorized||
                snapshot.ArtifactLastModifiedUtc==default||snapshot.AvailableUtc==default||
                snapshot.ArtifactLastModifiedUtc.Offset!=TimeSpan.Zero||snapshot.AvailableUtc.Offset!=TimeSpan.Zero||
                snapshot.ArtifactLastModifiedUtc>snapshot.AvailableUtc||
                snapshot.AvailableUtc-snapshot.ArtifactLastModifiedUtc>TimeSpan.FromDays(7)||
                snapshot.SourceEvidenceSha256 is not {Length:64}||
                snapshot.SourceEvidenceSha256.Any(c=>c is not (>= '0' and <= '9' or >= 'A' and <= 'F'))||
                snapshot.Companies is not {Count:>=1 and <=10000}||
                snapshot.Companies.Any(x=>x is null)||
                snapshot.RawRowCount is <1 or >10000||snapshot.ExactDuplicateCount<0||
                snapshot.ExactDuplicateCount!=snapshot.RawRowCount-snapshot.Companies.Count||
                snapshot.Companies.Select(x=>x.Cnpj).Distinct(StringComparer.Ordinal).Count()!=snapshot.Companies.Count||
                snapshot.Companies.Select(x=>x.CvmCode).Distinct().Count()!=snapshot.Companies.Count||
                snapshot.SemanticEvidenceSha256 is not {Length:64}||
                snapshot.SemanticEvidenceSha256!=CvmCompanyRegistryClient.ComputeSemanticEvidenceSha256(snapshot.Companies))
                return Failure("REJECTED",CvmEvidenceFailureReason.Projection);
            ct.ThrowIfCancellationRequested();
            int active=0,cancelled=0,other=0;
            foreach(var item in snapshot.Companies)
            {
                // Only fixed vocabulary counts; unknown status text is never emitted.
                switch(item.Status)
                {
                    case "ATIVO":active++;break;
                    case "CANCELADO":cancelled++;break;
                    default:other++;break;
                }
            }
            return new("ACCEPTED",Source,"CVM","ODbL",snapshot.ArtifactLastModifiedUtc,
                snapshot.AvailableUtc,snapshot.SourceEvidenceSha256,snapshot.Companies.Count,active,cancelled,other,null,
                snapshot.RawRowCount,snapshot.ExactDuplicateCount,snapshot.SemanticEvidenceSha256);
        }
        catch(CvmEvidenceFormatException ex){return Failure("REJECTED",ex.Reason,ex.CsvSyntaxDetail);}
        catch(CvmEvidenceUnavailableException ex){return Failure("UNAVAILABLE",ex.Reason);}
        catch(FormatException){return Failure("REJECTED",CvmEvidenceFailureReason.Unknown);}
        catch(InvalidOperationException){return Failure("UNAVAILABLE",CvmEvidenceFailureReason.Unknown);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){return Failure("ERROR",CvmEvidenceFailureReason.Unknown);}
    }

    private static RacCvmLiveEvidence Failure(string status,CvmEvidenceFailureReason? reason=null,
        CvmCsvSyntaxDetail? detail=null)
        =>new(status,Source,"CVM","ODbL",null,null,null,null,null,null,null,reason?.ToString(),null,null,null,detail?.ToString());
}
