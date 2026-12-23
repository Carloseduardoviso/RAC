using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCvmExactIdempotenceTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,18,0,0,TimeSpan.Zero);
    private const string Header="CNPJ_CIA;CD_CVM;SIT;DT_REG;DT_INI_SIT;DT_CANCEL;RESP";
    private const string First="12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;SYNTHETIC_PRIVATE_FIELD";
    private const string Second="98.765.432/0001-98;12346;CANCELADO;2010-01-01;2020-01-01;2020-01-01;OTHER_PRIVATE_FIXTURE";
    private static string Csv(IEnumerable<string> rows)=>Header+"\r\n"+string.Join("\r\n",rows)+"\r\n";
    private static string Hash(string csv)=>Convert.ToHexString(SHA256.HashData(Encoding.Latin1.GetBytes(csv)));

    private sealed class Clock:TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private sealed class Handler(string csv):HttpMessageHandler
    {
        public int Calls {get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            var response=new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage=request,
                Content=new ByteArrayContent(Encoding.Latin1.GetBytes(csv))
            };
            response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/csv");
            response.Content.Headers.LastModified=Now.AddHours(-1);
            return Task.FromResult(response);
        }
    }
    private static async Task<RacCvmLiveEvidence> Read(string csv)
    {
        var handler=new Handler(csv);
        using var client=new CvmCompanyRegistryClient(handler,new Clock());
        var evidence=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,client.ReadAsync,CancellationToken.None);
        Assert.Equal(1,handler.Calls);
        Assert.False(evidence.ListingVerified);
        Assert.False(evidence.TradingAuthorized);
        var serialized=JsonSerializer.Serialize(evidence);
        Assert.DoesNotContain("SYNTHETIC_PRIVATE_FIELD",serialized);
        Assert.DoesNotContain("OTHER_PRIVATE_FIXTURE",serialized);
        Assert.DoesNotContain("DIFFERENT_IGNORED_CONTACT",serialized);
        Assert.DoesNotContain("12345678000195",serialized);
        Assert.DoesNotContain("98.765.432/0001-98",serialized);
        return evidence;
    }
    private static (int Raw,int Exact,string Semantic) Aggregates(RacCvmLiveEvidence evidence)
    {
        using var json=JsonDocument.Parse(JsonSerializer.Serialize(evidence));
        var root=json.RootElement;
        return (root.GetProperty("RawRowCount").GetInt32(),root.GetProperty("ExactDuplicateCount").GetInt32(),
            root.GetProperty("SemanticEvidenceSha256").GetString()!);
    }
    private static void AssertRejected(RacCvmLiveEvidence evidence,string reason)
    {
        Assert.Equal("REJECTED",evidence.Result);
        Assert.Equal(reason,evidence.FailureReason);
        Assert.Null(evidence.Total);
        Assert.Null(evidence.Active);
        Assert.Null(evidence.Cancelled);
        Assert.Null(evidence.Other);
        Assert.Null(evidence.SourceEvidenceSha256);
        Assert.Null(evidence.ArtifactLastModifiedUtc);
        Assert.Null(evidence.AvailableUtc);
        using var json=JsonDocument.Parse(JsonSerializer.Serialize(evidence));
        foreach(var field in new[]{"RawRowCount","ExactDuplicateCount","SemanticEvidenceSha256"})
            Assert.Equal(JsonValueKind.Null,json.RootElement.GetProperty(field).ValueKind);
    }

    [Fact]
    public async Task Exact_semantic_duplicates_are_idempotent_but_raw_lineage_and_counts_remain_explicit()
    {
        var baselineCsv=Csv([First,Second]);
        var normalized=First.Replace("12.345.678/0001-95","12345678000195").Replace(";12345;",";0012345;")
            .Replace("SYNTHETIC_PRIVATE_FIELD","DIFFERENT_IGNORED_CONTACT");
        var repeatedCsv=Csv([Second,normalized,First,Second]);
        var baseline=await Read(baselineCsv);
        var repeated=await Read(repeatedCsv);
        Assert.Equal("ACCEPTED",repeated.Result);
        Assert.Equal("ACCEPTED",baseline.Result);
        Assert.Equal(2,repeated.Total);
        Assert.Equal(1,repeated.Active);
        Assert.Equal(1,repeated.Cancelled);
        Assert.Equal(0,repeated.Other);
        Assert.Null(repeated.FailureReason);
        var a=Aggregates(baseline);
        var b=Aggregates(repeated);
        Assert.Equal(2,a.Raw);Assert.Equal(0,a.Exact);
        Assert.Equal(4,b.Raw);Assert.Equal(2,b.Exact);
        Assert.Matches("^[0-9A-F]{64}$",a.Semantic);
        Assert.Equal(a.Semantic,b.Semantic);
        const string canonical="""{"Schema":"RAC_CVM_ISSUER_SEMANTIC_V1","Companies":[{"Cnpj":"12345678000195","CvmCode":12345,"Status":"ATIVO","RegistrationDate":"2018-01-01","StatusStartDate":"2018-01-01","CancellationDate":null},{"Cnpj":"98765432000198","CvmCode":12346,"Status":"CANCELADO","RegistrationDate":"2010-01-01","StatusStartDate":"2020-01-01","CancellationDate":"2020-01-01"}]}""";
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))),a.Semantic);
        Assert.Equal(Hash(baselineCsv),baseline.SourceEvidenceSha256);
        Assert.Equal(Hash(repeatedCsv),repeated.SourceEvidenceSha256);
        Assert.NotEqual(baseline.SourceEvidenceSha256,repeated.SourceEvidenceSha256);
        var changed=await Read(Csv([First.Replace("ATIVO","SUSPENSO"),Second]));
        Assert.Equal("ACCEPTED",changed.Result);
        Assert.NotEqual(a.Semantic,Aggregates(changed).Semantic);
    }

    [Theory]
    [InlineData("identity","DuplicateIdentity")]
    [InlineData("code","DuplicateCode")]
    [InlineData("cross-key","DuplicateCrossKey")]
    [InlineData("pair-status","DuplicatePairConflict")]
    [InlineData("pair-date","DuplicatePairConflict")]
    [InlineData("invalid-pair-status","Duplicate")]
    [InlineData("invalid-pair-date","Duplicate")]
    [InlineData("invalid-identity","Identity")]
    [InlineData("invalid-syntax","CsvSyntax")]
    public async Task Later_conflict_or_invalid_data_after_valid_exact_repetition_rejects_everything(string scenario,string reason)
    {
        var later=scenario switch
        {
            "identity"=>First.Replace(";12345;",";12347;"),
            "code"=>First.Replace("12.345.678/0001-95","11.222.333/0001-81"),
            "cross-key"=>First.Replace(";12345;",";12346;"),
            "pair-status"=>First.Replace("ATIVO","CANCELADO"),
            "pair-date"=>First.Replace("2018-01-01","2019-01-01"),
            "invalid-pair-status"=>First.Replace("ATIVO","<>"),
            "invalid-pair-date"=>First.Replace("2018-01-01","2026-02-30"),
            "invalid-identity"=>First.Replace(";12345;",";0;"),
            _=>First+";extra"
        };
        // A valid duplicate has already been seen before this distinct failing row.
        AssertRejected(await Read(Csv([First,First,Second,later])),reason);
    }

    [Fact]
    public async Task Duplicate_spam_counts_each_raw_data_row_against_original_cap()
    {
        var atCap=await Read(Csv(Enumerable.Repeat(First,10000)));
        Assert.Equal("ACCEPTED",atCap.Result);
        Assert.Equal(1,atCap.Total);
        var counts=Aggregates(atCap);
        Assert.Equal(10000,counts.Raw);
        Assert.Equal(9999,counts.Exact);
        Assert.Equal(Aggregates(await Read(Csv([First]))).Semantic,counts.Semantic);
        AssertRejected(await Read(Csv(Enumerable.Repeat(First,10001))),"Limit");
    }
}
