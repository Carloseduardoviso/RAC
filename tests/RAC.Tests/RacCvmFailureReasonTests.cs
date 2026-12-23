using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCvmFailureReasonTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,18,0,0,TimeSpan.Zero);
    private const string Header="CNPJ_CIA;CD_CVM;SIT;DT_REG;DT_INI_SIT;DT_CANCEL;RESP";
    private const string Valid="12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;SYNTHETIC_PRIVATE_FIELD";
    private sealed class Clock:TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private sealed class Fixture(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler
    {
        public int Calls {get;private set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            var response=await send(request,ct);
            response.RequestMessage??=request;
            return response;
        }
    }
    private static HttpResponseMessage Response(string csv)
    {
        var response=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Encoding.Latin1.GetBytes(csv))};
        response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/csv");
        response.Content.Headers.LastModified=Now.AddHours(-1);
        return response;
    }
    private static Fixture Handler(HttpResponseMessage response)=>new((_,_)=>Task.FromResult(response));

    [Theory]
    [InlineData("CNPJ_CIA;CD_CVM;SIT;DT_REG;DT_INI_SIT;DT_CANCEL;UNKNOWN",Valid,nameof(CvmEvidenceFailureReason.HeaderSchema))]
    [InlineData(Header,"12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;\"orphan",nameof(CvmEvidenceFailureReason.CsvSyntax))]
    [InlineData(Header,"12.345.678/0001-96;12345;ATIVO;2018-01-01;2018-01-01;;SYNTHETIC_PRIVATE_FIELD",nameof(CvmEvidenceFailureReason.Identity))]
    [InlineData(Header,"12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;x\r\n"+Valid,"DuplicateExact")]
    [InlineData(Header,"12.345.678/0001-95;12345;ATIVO;2026-02-30;2018-01-01;;SYNTHETIC_PRIVATE_FIELD",nameof(CvmEvidenceFailureReason.Date))]
    [InlineData(Header,"12.345.678/0001-95;12345;<>SYNTHETIC_PRIVATE_FIELD;2018-01-01;2018-01-01;;x",nameof(CvmEvidenceFailureReason.Status))]
    public async Task Format_failure_classifies_rule_without_identifying_row_or_value(string header,string row,
        string reason)
    {
        var handler=Handler(Response(header+"\r\n"+row+"\r\n"));
        using var client=new CvmCompanyRegistryClient(handler,new Clock());
        var ex=await Assert.ThrowsAsync<CvmEvidenceFormatException>(()=>client.ReadAsync(CancellationToken.None));
        Assert.IsAssignableFrom<FormatException>(ex);
        Assert.Equal(reason,ex.Reason.ToString());
        Assert.Equal("Invalid CVM issuer evidence format.",ex.Message);
        Assert.Null(ex.InnerException);
        Assert.Empty(ex.Data);
        Assert.Equal(1,handler.Calls);
    }

    [Theory]
    [InlineData("exact","DuplicateExact")]
    [InlineData("normalized-exact","DuplicateExact")]
    [InlineData("identity","DuplicateIdentity")]
    [InlineData("code","DuplicateCode")]
    [InlineData("cross-key","DuplicateCrossKey")]
    [InlineData("pair-status","DuplicatePairConflict")]
    [InlineData("pair-date","DuplicatePairConflict")]
    [InlineData("pair-invalid-status","Duplicate")]
    [InlineData("pair-invalid-date","Duplicate")]
    [InlineData("invalid-identity-before-duplicate","Identity")]
    public async Task Duplicate_subtype_is_bounded_semantic_and_never_returns_partial_snapshot(string scenario,string reason)
    {
        const string second="98.765.432/0001-98;12346;ATIVO;2018-01-01;2018-01-01;;SYNTHETIC_PRIVATE_FIELD";
        var repeat=scenario switch
        {
            "exact"=>Valid.Replace("SYNTHETIC_PRIVATE_FIELD","DIFFERENT_IGNORED_CONTACT"),
            "normalized-exact"=>Valid.Replace("12.345.678/0001-95","12345678000195").Replace(";12345;",";0012345;"),
            "identity"=>Valid.Replace(";12345;",";12346;"),
            "code"=>second.Replace(";12346;",";12345;"),
            "cross-key"=>second+"\r\n"+Valid.Replace(";12345;",";12346;"),
            "pair-status"=>Valid.Replace("ATIVO","CANCELADO"),
            "pair-date"=>Valid.Replace("2018-01-01","2019-01-01"),
            "pair-invalid-status"=>Valid.Replace("ATIVO","<>SYNTHETIC_PRIVATE_FIELD"),
            "pair-invalid-date"=>Valid.Replace("2018-01-01","2026-02-30"),
            _=>Valid.Replace(";12345;",";0;")
        };
        var handler=Handler(Response(Header+"\r\n"+Valid+"\r\n"+repeat+"\r\n"));
        using var client = new CvmCompanyRegistryClient(handler,new Clock());
        var evidence=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,client.ReadAsync,CancellationToken.None);
        Assert.Equal(1,handler.Calls);
        Assert.Equal("REJECTED",evidence.Result);
        Assert.Equal(reason,evidence.FailureReason);
        Assert.Null(evidence.Total);
        Assert.Null(evidence.Active);
        Assert.Null(evidence.Cancelled);
        Assert.Null(evidence.Other);
        Assert.Null(evidence.SourceEvidenceSha256);
        Assert.Null(evidence.ArtifactLastModifiedUtc);
        Assert.Null(evidence.AvailableUtc);
        Assert.False(evidence.ListingVerified);
        Assert.False(evidence.TradingAuthorized);
        var report=JsonSerializer.Serialize(evidence);
        Assert.DoesNotContain("SYNTHETIC_PRIVATE_FIELD",report);
        Assert.DoesNotContain("DIFFERENT_IGNORED_CONTACT",report);
        Assert.DoesNotContain("12.345.678/0001-95",report);
        Assert.DoesNotContain("12345678000195",report);
        Assert.DoesNotContain("98765432000198",report);
        Assert.DoesNotContain("12345",report);
    }

    [Fact]
    public async Task Field_limit_is_explicit_not_a_schema_or_identity_guess()
    {
        using var client=new CvmCompanyRegistryClient(Handler(Response(Header+"\r\n"+
            Valid.Replace("SYNTHETIC_PRIVATE_FIELD",new string('X',4097))+"\r\n")),new Clock());
        var ex=await Assert.ThrowsAsync<CvmEvidenceFormatException>(()=>client.ReadAsync(CancellationToken.None));
        Assert.Equal(CvmEvidenceFailureReason.Limit,ex.Reason);
        Assert.DoesNotContain("XXXX",ex.Message);
    }

    [Theory]
    [InlineData("http",nameof(CvmEvidenceFailureReason.HttpStatus))]
    [InlineData("mime",nameof(CvmEvidenceFailureReason.HttpMetadata))]
    [InlineData("charset",nameof(CvmEvidenceFailureReason.UnsupportedEncoding))]
    [InlineData("contentEncoding",nameof(CvmEvidenceFailureReason.UnsupportedEncoding))]
    [InlineData("stale",nameof(CvmEvidenceFailureReason.Freshness))]
    [InlineData("missing",nameof(CvmEvidenceFailureReason.Freshness))]
    [InlineData("length",nameof(CvmEvidenceFailureReason.Limit))]
    public async Task Unavailable_failure_classifies_metadata_without_raw_headers(string kind,string reason)
    {
        using var response=Response(Header+"\r\n"+Valid+"\r\n");
        switch(kind)
        {
            case "http":response.StatusCode=HttpStatusCode.TooManyRequests;break;
            case "mime":response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/html");break;
            case "charset":response.Content.Headers.ContentType!.CharSet="utf-8";break;
            case "contentEncoding":response.Content.Headers.ContentEncoding.Add("gzip");break;
            case "stale":response.Content.Headers.LastModified=Now.AddDays(-8);break;
            case "missing":response.Content.Headers.LastModified=null;break;
            case "length":response.Content.Headers.ContentLength=4*1024*1024+1;break;
        }
        using var client=new CvmCompanyRegistryClient(Handler(response),new Clock());
        var ex=await Assert.ThrowsAsync<CvmEvidenceUnavailableException>(()=>client.ReadAsync(CancellationToken.None));
        Assert.IsAssignableFrom<InvalidOperationException>(ex);
        Assert.Equal(reason,ex.Reason.ToString());
        Assert.Equal("CVM issuer evidence unavailable.",ex.Message);
        Assert.Null(ex.InnerException);
        Assert.Empty(ex.Data);
    }

    [Fact]
    public async Task Transport_deadline_and_caller_cancel_are_not_conflated()
    {
        using(var client=new CvmCompanyRegistryClient(new Fixture((_,_)=>Task.FromException<HttpResponseMessage>(
            new HttpRequestException("SYNTHETIC_PRIVATE_FIELD"))),new Clock()))
        {
            var ex=await Assert.ThrowsAsync<CvmEvidenceUnavailableException>(()=>client.ReadAsync(CancellationToken.None));
            Assert.Equal(CvmEvidenceFailureReason.Transport,ex.Reason);
            Assert.Null(ex.InnerException);
        }
        var handler=new Fixture(async(_,ct)=>{
            await Task.Delay(Timeout.InfiniteTimeSpan,ct);
            throw new InvalidOperationException("Unreachable.");
        });
        using var slow=new CvmCompanyRegistryClient(handler,new Clock(),TimeSpan.FromMilliseconds(100));
        var deadline=await Assert.ThrowsAsync<CvmEvidenceUnavailableException>(()=>slow.ReadAsync(CancellationToken.None));
        Assert.Equal(CvmEvidenceFailureReason.Deadline,deadline.Reason);
        using var caller=new CancellationTokenSource(TimeSpan.FromMilliseconds(10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>slow.ReadAsync(caller.Token));
    }

    [Fact]
    public async Task Smoke_returns_only_reason_enum_and_preserves_unknown_and_cancellation()
    {
        foreach(var (exception,result,reason) in new (Exception,string,string)[]{
            (new CvmEvidenceFormatException(CvmEvidenceFailureReason.Identity),"REJECTED","Identity"),
            (new CvmEvidenceUnavailableException(CvmEvidenceFailureReason.Freshness),"UNAVAILABLE","Freshness"),
            (new FormatException("SYNTHETIC_PRIVATE_FIELD"),"REJECTED","Unknown"),
            (new InvalidOperationException("SYNTHETIC_PRIVATE_FIELD"),"UNAVAILABLE","Unknown"),
            (new IOException("SYNTHETIC_PRIVATE_FIELD"),"ERROR","Unknown")})
        {
            var report=await RacCvmLiveSmoke.RunAsync(RacCvmLiveSmoke.Consent,
                _=>Task.FromException<CvmCompanyRegistrySnapshot>(exception),CancellationToken.None);
            Assert.Equal(result,report.Result);
            Assert.Equal(reason,report.FailureReason);
            Assert.Null(report.Total);
            Assert.Null(report.SourceEvidenceSha256);
            Assert.DoesNotContain("SYNTHETIC_PRIVATE_FIELD",JsonSerializer.Serialize(report));
        }
    }
}
