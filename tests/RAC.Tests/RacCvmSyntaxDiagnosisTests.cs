using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCvmSyntaxDiagnosisTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,18,0,0,TimeSpan.Zero);
    private const string Header="CNPJ_CIA;CD_CVM;SIT;DT_REG;DT_INI_SIT;DT_CANCEL;RESP";
    private const string Private="SYNTHETIC_PRIVATE_FIELD";
    private const string Valid="12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;"+Private;
    private const string Second="98.765.432/0001-98;12346;ATIVO;2018-01-01;2018-01-01;;";
    private sealed class Clock:TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private sealed class Fixture(string csv):HttpMessageHandler
    {
        public int Calls {get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            var response=new HttpResponseMessage(HttpStatusCode.OK)
                {RequestMessage=request,Content=new ByteArrayContent(Encoding.Latin1.GetBytes(csv))};
            response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/csv");
            response.Content.Headers.LastModified=Now.AddHours(-1);
            return Task.FromResult(response);
        }
    }

    [Theory]
    [InlineData("missing","MissingColumns")]
    [InlineData("excess","ExcessColumns")]
    [InlineData("no-data","NoData")]
    [InlineData("unquoted-quote","UnexpectedQuote")]
    [InlineData("unclosed","UnterminatedQuote")]
    [InlineData("bare-cr","BareCr")]
    [InlineData("after-quote","AfterQuote")]
    [InlineData("tab","Tab")]
    [InlineData("ascii-control","AsciiControl")]
    [InlineData("del-control","AsciiControl")]
    [InlineData("c1-control","C1Control")]
    public async Task Deterministic_syntax_subtype_preserves_legacy_rejection_and_aggregate_only_report(
        string scenario,string detail)
    {
        string prefix=Header+"\r\n";
        string malformed=scenario switch
        {
            "missing"=>Second.TrimEnd(';')+"\r\n",
            "excess"=>Second+Private+";extra\r\n",
            "unquoted-quote"=>Second+Private+"\"x\r\n",
            "unclosed"=>Second+"\""+Private,
            "bare-cr"=>Second+Private+"\r",
            "after-quote"=>Second+"\""+Private+"\" \r\n",
            "tab"=>Second+"\""+Private+"\t\"\r\n",
            "ascii-control"=>Second+Private+"\u0000\r\n",
            "del-control"=>Second+Private+"\u007f\r\n",
            "c1-control"=>Second+"\""+Private+"\u0085\"\r\n",
            _=>""
        };
        string csv=scenario=="no-data"?prefix:prefix+Valid+"\r\n"+malformed;
        var handler=new Fixture(csv);
        using var client=new CvmCompanyRegistryClient(handler,new Clock());
        var ex=await Assert.ThrowsAsync<CvmEvidenceFormatException>(()=>client.ReadAsync(CancellationToken.None));
        Assert.Equal(CvmEvidenceFailureReason.CsvSyntax,ex.Reason);
        Assert.Equal(detail,ex.CsvSyntaxDetail?.ToString());
        Assert.Equal("Invalid CVM issuer evidence format.",ex.Message);
        Assert.Null(ex.InnerException);
        Assert.Empty(ex.Data);
        Assert.Equal(1,handler.Calls);
        var reportHandler=new Fixture(csv);
        using var reportClient=new CvmCompanyRegistryClient(reportHandler,new Clock());
        var report=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,reportClient.ReadAsync,CancellationToken.None);
        Assert.Equal(1,reportHandler.Calls);
        Assert.Equal("REJECTED",report.Result);
        Assert.Equal("CsvSyntax",report.FailureReason);
        Assert.Equal(detail,report.CsvSyntaxDetail);
        Assert.Null(report.Total);
        Assert.Null(report.Active);
        Assert.Null(report.Cancelled);
        Assert.Null(report.Other);
        Assert.Null(report.RawRowCount);
        Assert.Null(report.ExactDuplicateCount);
        Assert.Null(report.SourceEvidenceSha256);
        Assert.Null(report.SemanticEvidenceSha256);
        Assert.Null(report.ArtifactLastModifiedUtc);
        Assert.Null(report.AvailableUtc);
        Assert.False(report.ListingVerified);
        Assert.False(report.TradingAuthorized);
        using var json=JsonDocument.Parse(JsonSerializer.Serialize(report));
        Assert.Equal(new[]{"Active","ArtifactLastModifiedUtc","Attribution","AvailableUtc","Cancelled","CsvSyntaxDetail",
            "ExactDuplicateCount","FailureReason","License","ListingVerified","Other","RawRowCount","Result",
            "SemanticEvidenceSha256","SourceEvidenceSha256","SourceUrl","Total","TradingAuthorized"},
            json.RootElement.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Private,json.RootElement.GetRawText());
        Assert.DoesNotContain("12345",json.RootElement.GetRawText());
        Assert.DoesNotContain("98.765.432",json.RootElement.GetRawText());
    }

    [Fact]
    public async Task Header_schema_and_valid_csv_have_no_syntax_detail()
    {
        foreach(var (csv,result,reason) in new[]{
            (Header.Replace("RESP","UNKNOWN")+"\r\n"+Valid,"REJECTED","HeaderSchema"),
            (Header+"\r\n"+Valid,"ACCEPTED",(string?)null)})
        {
            var handler=new Fixture(csv);
            using var client=new CvmCompanyRegistryClient(handler,new Clock());
            var report=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,client.ReadAsync,CancellationToken.None);
            Assert.Equal(1,handler.Calls);
            Assert.Equal(result,report.Result);
            Assert.Equal(reason,report.FailureReason);
            Assert.Null(report.CsvSyntaxDetail);
        }
    }
}