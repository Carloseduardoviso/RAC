using System.Text.Json;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCvmLiveSmokeContractTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,18,0,0,TimeSpan.Zero);
    private const string Source="https://dados.cvm.gov.br/dados/CIA_ABERTA/CAD/DADOS/cad_cia_aberta.csv";

    private static CvmCompanyRegistrySnapshot Fixture()
    {
        var companies=new CvmCompanyRegistryEntry[]{
            new("12345678000195",12345,"ATIVO",new DateOnly(2018,1,1),null,null),
            new("98765432000198",12346,"CANCELADO",new DateOnly(2018,1,1),null,new DateOnly(2020,1,1)),
            new("98765432000197",12347,"SYNTHETIC_CONTACT_IGNORED",null,null,null)};
        return new(Source,"ODbL","CVM",Now.AddHours(-3),Now,new string('A',64),companies,
            4,1,CvmCompanyRegistryClient.ComputeSemanticEvidenceSha256(companies));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("PUBLIC_ISSUER_METADATA_ONLY ")]
    [InlineData("public_issuer_metadata_only")]
    public async Task Default_off_and_nonexact_consent_never_call_reader(string? consent)
    {
        int calls=0;
        var evidence=await RacCvmLiveSmoke.RunAsync(consent,_=>{
            calls++;
            return Task.FromResult(Fixture());
        },CancellationToken.None);
        Assert.Equal(0,calls);
        Assert.Equal("NOT_RUN",evidence.Result);
        Assert.Null(evidence.FailureReason);
        Assert.Null(evidence.Total);
        Assert.Null(evidence.RawRowCount);
        Assert.Null(evidence.ExactDuplicateCount);
        Assert.Null(evidence.SemanticEvidenceSha256);
        Assert.Null(evidence.SourceEvidenceSha256);
    }

    [Fact]
    public async Task Consented_fixture_calls_once_and_emits_only_fixed_aggregate_contract()
    {
        int calls=0;
        var evidence=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,_=>{
            calls++;
            return Task.FromResult(Fixture());
        },CancellationToken.None);
        Assert.Equal(1,calls);
        Assert.Equal("ACCEPTED",evidence.Result);
        Assert.Null(evidence.FailureReason);
        Assert.Equal(3,evidence.Total);
        Assert.Equal(4,evidence.RawRowCount);
        Assert.Equal(1,evidence.ExactDuplicateCount);
        Assert.Equal(Fixture().SemanticEvidenceSha256,evidence.SemanticEvidenceSha256);
        Assert.Equal(1,evidence.Active);
        Assert.Equal(1,evidence.Cancelled);
        Assert.Equal(1,evidence.Other);
        Assert.Equal(Now,evidence.AvailableUtc);
        Assert.Equal(Now.AddHours(-3),evidence.ArtifactLastModifiedUtc);
        Assert.Equal(new string('A',64),evidence.SourceEvidenceSha256);
        Assert.Equal("CVM",evidence.Attribution);
        Assert.Equal("ODbL",evidence.License);
        Assert.Equal(Source,evidence.SourceUrl);
        Assert.False(evidence.ListingVerified);
        Assert.False(evidence.TradingAuthorized);
        using var json=JsonDocument.Parse(JsonSerializer.Serialize(evidence));
        Assert.Equal(new[]{"Active","ArtifactLastModifiedUtc","Attribution","AvailableUtc","Cancelled","CsvSyntaxDetail","ExactDuplicateCount","FailureReason",
            "License","ListingVerified","Other","RawRowCount","Result","SemanticEvidenceSha256","SourceEvidenceSha256","SourceUrl","Total","TradingAuthorized"},
            json.RootElement.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("12345678000195",json.RootElement.GetRawText());
        Assert.DoesNotContain("12345",json.RootElement.GetRawText());
        Assert.DoesNotContain("SYNTHETIC_CONTACT_IGNORED",json.RootElement.GetRawText());
    }

    [Fact]
    public async Task Failure_reports_neither_raw_message_nor_fallback_or_partial_counts()
    {
        foreach(var (exception,status) in new (Exception,string)[]{
            (new FormatException("SYNTHETIC_PRIVATE_FIELD"),"REJECTED"),
            (new InvalidOperationException("SYNTHETIC_PRIVATE_FIELD"),"UNAVAILABLE"),
            (new IOException("SYNTHETIC_PRIVATE_FIELD"),"ERROR")})
        {
            int calls=0;
            var evidence=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,_=>{
                calls++;
                return Task.FromException<CvmCompanyRegistrySnapshot>(exception);
            },CancellationToken.None);
            Assert.Equal(1,calls);
            Assert.Equal(status,evidence.Result);
            Assert.Equal("Unknown",evidence.FailureReason);
            Assert.Null(evidence.Total);
            Assert.Null(evidence.RawRowCount);
            Assert.Null(evidence.ExactDuplicateCount);
            Assert.Null(evidence.SemanticEvidenceSha256);
            Assert.Null(evidence.AvailableUtc);
            Assert.Null(evidence.SourceEvidenceSha256);
            Assert.DoesNotContain("SYNTHETIC_PRIVATE_FIELD",JsonSerializer.Serialize(evidence));
        }
    }

    [Fact]
    public async Task Mismatched_or_invalid_evidence_is_rejected_without_echo()
    {
        foreach(var invalid in new[]{
            Fixture() with {SourceUrl="https://example.invalid/"},
            Fixture() with {License="unexpected"},
            Fixture() with {Attribution="unexpected"},
            Fixture() with {AvailableUtc=Now.AddDays(8)},
            Fixture() with {AvailableUtc=Now.AddHours(-4)},
            Fixture() with {AvailableUtc=Now.ToOffset(TimeSpan.FromHours(-3))},
            Fixture() with {SourceEvidenceSha256="SYNTHETIC_PRIVATE_FIELD"},
            Fixture() with {RawRowCount=2},
            Fixture() with {RawRowCount=10001},
            Fixture() with {ExactDuplicateCount=-1},
            Fixture() with {ExactDuplicateCount=0},
            Fixture() with {SemanticEvidenceSha256=new string('B',64)},
            Fixture() with {SemanticEvidenceSha256="SYNTHETIC_PRIVATE_FIELD"},
            Fixture() with {Companies=Array.Empty<CvmCompanyRegistryEntry>()}})
        {
            var evidence=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,_=>Task.FromResult(invalid),
                CancellationToken.None);
            Assert.Equal("REJECTED",evidence.Result);
            Assert.Equal("Projection",evidence.FailureReason);
            Assert.Null(evidence.Total);
            Assert.Null(evidence.RawRowCount);
            Assert.Null(evidence.ExactDuplicateCount);
            Assert.Null(evidence.SemanticEvidenceSha256);
            Assert.Equal(Source,evidence.SourceUrl);
            Assert.DoesNotContain("unexpected",JsonSerializer.Serialize(evidence));
            Assert.DoesNotContain("SYNTHETIC_PRIVATE_FIELD",JsonSerializer.Serialize(evidence));
        }
    }

    [Fact]
    public async Task Projection_rejects_duplicate_unique_rows_even_with_consistent_counts_and_digest()
    {
        var fixture=Fixture();
        var companies=new[]{fixture.Companies[0],fixture.Companies[0],fixture.Companies[2]};
        var forged=fixture with {Companies=companies,SemanticEvidenceSha256=CvmCompanyRegistryClient.ComputeSemanticEvidenceSha256(companies)};
        var evidence=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,_=>Task.FromResult(forged),CancellationToken.None);
        Assert.Equal("REJECTED",evidence.Result);
        Assert.Equal("Projection",evidence.FailureReason);
        Assert.Null(evidence.Total);
        Assert.Null(evidence.RawRowCount);
        Assert.Null(evidence.ExactDuplicateCount);
        Assert.Null(evidence.SemanticEvidenceSha256);
    }

    [Fact]
    public async Task Caller_cancellation_does_not_start_the_reader()
    {
        using var cancelled=new CancellationTokenSource();
        cancelled.Cancel();
        int calls=0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,
            _=>{calls++;return Task.FromResult(Fixture());},cancelled.Token));
        Assert.Equal(0,calls);
    }
}
