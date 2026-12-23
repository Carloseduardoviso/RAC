using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCvmCompanyRegistryTests
{
    private static readonly DateTimeOffset Now = new(2026,12,22,18,0,0,TimeSpan.Zero);
    private const string Header = "CNPJ_CIA;CD_CVM;SIT;DT_REG;DT_INI_SIT;DT_CANCEL;EMAIL_RESP;RESP";
    private const string Row1 = "12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;synthetic@example.invalid;\"unused; fixture\"";
    private const string Row2 = "98.765.432/0001-98;12346;CANCELADO;2010-01-01;2020-01-01;2020-01-01;;";
    private const string Source = "https://dados.cvm.gov.br/dados/CIA_ABERTA/CAD/DADOS/cad_cia_aberta.csv";
    private static byte[] Bytes(string csv) => Encoding.Latin1.GetBytes(csv);
    private static string Csv(params string[] rows) => Header+"\r\n"+string.Join("\r\n",rows)+"\r\n";
    private sealed class FixtureClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private sealed class Handler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls {get;private set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal(Source,request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.Null(request.Content);
            var response=await send(request,ct);
            response.RequestMessage ??=request;
            return response;
        }
    }
    private static HttpResponseMessage Response(byte[] payload, DateTimeOffset? modified,
        string media="application/octet-stream", HttpStatusCode status=HttpStatusCode.OK)
    {
        var response=new HttpResponseMessage(status){Content=new ByteArrayContent(payload)};
        response.Content.Headers.ContentType=new MediaTypeHeaderValue(media);
        response.Content.Headers.LastModified=modified;
        return response;
    }
    private static CvmCompanyRegistryClient Client(HttpResponseMessage response,out Handler handler)
    {
        handler=new Handler((_,_)=>Task.FromResult(response));
        return new CvmCompanyRegistryClient(handler,new FixtureClock());
    }

    [Fact]
    public async Task Official_metadata_is_bounded_reproducible_and_never_a_listing()
    {
        var payload=Bytes(Csv(Row2,Row1));
        using var client=Client(Response(payload,Now.AddHours(-8)),out var handler);
        var snapshot=await client.ReadAsync(CancellationToken.None);
        Assert.Equal(1,handler.Calls);
        Assert.Equal(Source,snapshot.SourceUrl);
        Assert.Equal("ODbL",snapshot.License);
        Assert.Equal("CVM",snapshot.Attribution);
        Assert.Equal(Now.AddHours(-8),snapshot.ArtifactLastModifiedUtc);
        Assert.Equal(Now,snapshot.AvailableUtc);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(payload)),snapshot.SourceEvidenceSha256);
        Assert.False(snapshot.TradingAuthorized);
        Assert.False(snapshot.ListingVerified);
        Assert.Equal(2,snapshot.Companies.Count);
        var active=snapshot.Companies[0];
        Assert.Equal("12345678000195",active.Cnpj);
        Assert.Equal(12345,active.CvmCode);
        Assert.Equal("ATIVO",active.Status);
        Assert.Equal(new DateOnly(2018,1,1),active.RegistrationDate);
        Assert.Null(active.CancellationDate);
        Assert.Equal(new DateOnly(2020,1,1),snapshot.Companies[1].CancellationDate);
        var json=System.Text.Json.JsonSerializer.Serialize(snapshot);
        Assert.DoesNotContain("synthetic@example.invalid",json);
        Assert.DoesNotContain("unused",json);
        Assert.DoesNotContain("ticker",json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Quoted_latin1_semicolons_and_multiline_ignored_columns_are_safe()
    {
        var row=Row1.Replace("ATIVO","\"SITUAÇÃO ESPECIAL\"")
            .Replace("unused; fixture","ignored;\r\n\"\"value\"\"");
        using var client=Client(Response(Bytes(Csv(row)),Now.AddDays(-1),"text/csv"),out _);
        var snapshot=await client.ReadAsync(CancellationToken.None);
        Assert.Equal("SITUAÇÃO ESPECIAL",Assert.Single(snapshot.Companies).Status);
    }

    [Theory]
    [InlineData("CNPJ_CIA;CD_CVM;SIT;DT_REG;DT_INI_SIT;DT_CANCEL;EMAIL_RESP;EMAIL_RESP")]
    [InlineData("CNPJ_CIA;CD_CVM;UNKNOWN;DT_REG;DT_INI_SIT;DT_CANCEL;EMAIL_RESP;RESP")]
    [InlineData("CNPJ_CIA;CD_CVM;SIT;DT_REG;DT_INI_SIT;DT_CANCEL;UNKNOWN;RESP")]
    public async Task Unknown_duplicate_or_missing_header_fails_closed(string header)
    {
        using var client=Client(Response(Bytes(header+"\r\n"+Row1),Now.AddDays(-1)),out _);
        await Assert.ThrowsAnyAsync<FormatException>(()=>client.ReadAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("12.345.678/0001-96;12345;ATIVO;2018-01-01;2018-01-01;;x;y")]
    [InlineData("12.345.678/0001-95;12345678;ATIVO;2018-01-01;2018-01-01;;x;y")]
    [InlineData("12.345.678/0001-95;12345;;2018-01-01;2018-01-01;;x;y")]
    [InlineData("12.345.678/0001-95;12345;ATIVO;2026-02-30;2018-01-01;;x;y")]
    [InlineData("12.345.678/0001-95;12345;ATIVO;2027-01-01;2018-01-01;;x;y")]
    [InlineData("12.345.678/0001-95;12345;ATIVO;2018-01-01;2017-01-01;;x;y")]
    [InlineData("12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;x")]
    [InlineData("12.345.678/0001-95;12345;ATIVO;2018-01-01;2018-01-01;;x;\"unterminated")]
    public async Task Malformed_record_rejects_entire_snapshot_without_row_echo(string row)
    {
        using var client=Client(Response(Bytes(Csv(Row2,row)),Now.AddDays(-1)),out _);
        var ex=await Assert.ThrowsAnyAsync<FormatException>(()=>client.ReadAsync(CancellationToken.None));
        Assert.DoesNotContain(row,ex.Message);
    }

    [Fact]
    public async Task Duplicate_identity_or_code_is_denied_even_if_identical()
    {
        foreach(var duplicate in new[]{Row1,Row1.Replace("ATIVO","CANCELADO"),
            Row2.Replace("12346","12345")})
        {
            using var client=Client(Response(Bytes(Csv(Row1,duplicate)),Now.AddDays(-1)),out _);
            await Assert.ThrowsAnyAsync<FormatException>(()=>client.ReadAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task Unavailable_stale_future_redirect_or_non_csv_is_not_fallback()
    {
        foreach(var response in new[]{
            Response(Bytes(Csv(Row1)),null),
            Response(Bytes(Csv(Row1)),Now.AddDays(-8)),
            Response(Bytes(Csv(Row1)),Now.AddSeconds(1)),
            Response(Bytes(Csv(Row1)),Now.AddDays(-1),"text/html"),
            Response(Bytes(Csv(Row1)),Now.AddDays(-1),status:HttpStatusCode.Redirect),
            Response(Bytes(Csv(Row1)),Now.AddDays(-1),status:HttpStatusCode.TooManyRequests)})
        {
            using var client=Client(response,out var handler);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(()=>client.ReadAsync(CancellationToken.None));
            Assert.Equal(1,handler.Calls);
        }
    }

    [Fact]
    public async Task Oversize_declared_and_streamed_are_rejected_without_partial_rows()
    {
        using(var client=Client(Response(new byte[4*1024*1024+1],Now.AddDays(-1)),out _))
            await Assert.ThrowsAnyAsync<InvalidOperationException>(()=>client.ReadAsync(CancellationToken.None));
        var handler=new Handler((_,_)=>{
            var response=new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new NonSeeking(new byte[4*1024*1024+1]))};
            response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/csv");
            response.Content.Headers.LastModified=Now.AddDays(-1);
            return Task.FromResult(response);
        });
        using var streamed=new CvmCompanyRegistryClient(handler,new FixtureClock());
        await Assert.ThrowsAnyAsync<InvalidOperationException>(()=>streamed.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Deadline_covers_stream_and_external_cancellation_is_not_translated()
    {
        var handler=new Handler((_,_)=>{
            var response=new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new SlowStream())};
            response.Content.Headers.ContentType=new MediaTypeHeaderValue("text/csv");
            response.Content.Headers.LastModified=Now.AddDays(-1);
            return Task.FromResult(response);
        });
        using var client=new CvmCompanyRegistryClient(handler,new FixtureClock(),TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<InvalidOperationException>(()=>client.ReadAsync(CancellationToken.None));
        using var caller=new CancellationTokenSource(TimeSpan.FromMilliseconds(10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>client.ReadAsync(caller.Token));
    }
    private sealed class NonSeeking(byte[] data):MemoryStream(data)
    {
        public override bool CanSeek=>false;
    }
    private sealed class SlowStream:MemoryStream
    {
        public override bool CanSeek=>false;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan,cancellationToken);
            return 0;
        }
    }
}
