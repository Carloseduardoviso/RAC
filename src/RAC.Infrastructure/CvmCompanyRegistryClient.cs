using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Infrastructure;

internal sealed record CvmCompanyRegistryEntry(string Cnpj,int CvmCode,string Status,
    DateOnly? RegistrationDate,DateOnly? StatusStartDate,DateOnly? CancellationDate);

internal sealed record CvmCompanyRegistrySnapshot(string SourceUrl,string License,string Attribution,
    DateTimeOffset ArtifactLastModifiedUtc,DateTimeOffset AvailableUtc,string SourceEvidenceSha256,
    IReadOnlyList<CvmCompanyRegistryEntry> Companies,int RawRowCount,int ExactDuplicateCount,string SemanticEvidenceSha256)
{
    public bool ListingVerified => false;
    public bool TradingAuthorized => false;
}

/// <summary>Optional isolated issuer evidence reader. Not an instrument or trading adapter.</summary>
internal sealed class CvmCompanyRegistryClient : IDisposable
{
    private const string Source = "https://dados.cvm.gov.br/dados/CIA_ABERTA/CAD/DADOS/cad_cia_aberta.csv";
    private static readonly Uri SourceUri = new(Source);
    private const int MaximumBytes = 4*1024*1024;
    private const int MaximumRows = 10000;
    private static readonly string[] Required =
        ["CNPJ_CIA","CD_CVM","SIT","DT_REG","DT_INI_SIT","DT_CANCEL"];
    private static readonly HashSet<string> KnownColumns = new(StringComparer.Ordinal)
    {
        "AUDITOR","BAIRRO","BAIRRO_RESP","CATEG_REG","CD_CVM","CEP","CEP_RESP",
        "CNPJ_AUDITOR","CNPJ_CIA","COMPL","COMPL_RESP","CONTROLE_ACIONARIO",
        "DDD_FAX","DDD_FAX_RESP","DDD_TEL","DDD_TEL_RESP","DENOM_COMERC","DENOM_SOCIAL",
        "DT_CANCEL","DT_CONST","DT_INI_CATEG","DT_INI_RESP","DT_INI_SIT","DT_INI_SIT_EMISSOR","DT_REG",
        "EMAIL","EMAIL_RESP","FAX","FAX_RESP","LOGRADOURO","LOGRADOURO_RESP",
        "MOTIVO_CANCEL","MUN","MUN_RESP","PAIS","PAIS_RESP","RESP","SETOR_ATIV",
        "SIT","SIT_EMISSOR","TEL","TEL_RESP","TP_ENDER","TP_MERC","TP_RESP","UF","UF_RESP"
    };
    private readonly HttpClient http;
    private readonly TimeProvider clock;
    private readonly TimeSpan timeout;
    internal CvmCompanyRegistryClient() : this(new HttpClientHandler
    {
        AllowAutoRedirect=false, UseCookies=false, UseProxy=false,
        UseDefaultCredentials=false, Credentials=null,
        AutomaticDecompression=DecompressionMethods.None
    },TimeProvider.System) {}

    // Internal test seam; production callers cannot supply endpoints or auth headers.
    internal CvmCompanyRegistryClient(HttpMessageHandler handler,TimeProvider clock,TimeSpan? testDeadline=null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        this.clock=clock??throw new ArgumentNullException(nameof(clock));
        timeout=testDeadline??TimeSpan.FromSeconds(20);
        if(timeout<=TimeSpan.Zero||timeout>TimeSpan.FromSeconds(20))
            throw new ArgumentOutOfRangeException(nameof(testDeadline));
        http=new HttpClient(handler,disposeHandler:true){Timeout=Timeout.InfiniteTimeSpan};
    }

    internal async Task<CvmCompanyRegistrySnapshot> ReadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        using var request=new HttpRequestMessage(HttpMethod.Get,SourceUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/csv"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        var bytes=new byte[MaximumBytes+1];
        try
        {
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
            var content=response.Content.Headers;
            var media=content.ContentType?.MediaType;
            var charset=content.ContentType?.CharSet;
            if(response.StatusCode!=HttpStatusCode.OK)
                throw Unavailable(CvmEvidenceFailureReason.HttpStatus);
            if(response.RequestMessage?.RequestUri!=SourceUri||response.RequestMessage.Method!=HttpMethod.Get||
                !(string.Equals(media,"text/csv",StringComparison.OrdinalIgnoreCase)||
                  string.Equals(media,"application/octet-stream",StringComparison.OrdinalIgnoreCase))||
                content.ContentLength is <=0)
                throw Unavailable(CvmEvidenceFailureReason.HttpMetadata);
            if(charset is not null&&!string.Equals(charset.Trim((char)34),"iso-8859-1",StringComparison.OrdinalIgnoreCase)||
                content.ContentEncoding.Count!=0)
                throw Unavailable(CvmEvidenceFailureReason.UnsupportedEncoding);
            if(content.ContentLength>MaximumBytes)
                throw Unavailable(CvmEvidenceFailureReason.Limit);
            if(content.LastModified is not { } modified)
                throw Unavailable(CvmEvidenceFailureReason.Freshness);
            modified=modified.ToUniversalTime();
            ValidateFreshness(modified,clock.GetUtcNow());
            int length=0;
            await using(var stream=await response.Content.ReadAsStreamAsync(deadline.Token))
            {
                while(length<bytes.Length)
                {
                    var read=await stream.ReadAsync(bytes.AsMemory(length),deadline.Token);
                    if(read==0)break;
                    length+=read;
                }
            }
            if(length>MaximumBytes)
                throw Unavailable(CvmEvidenceFailureReason.Limit);
            if(length==0||content.ContentLength is { } expected&&expected!=length)
                throw Unavailable(CvmEvidenceFailureReason.HttpMetadata);
            var available=clock.GetUtcNow().ToUniversalTime();
            ValidateFreshness(modified,available);
            var parsed=Parse(bytes.AsSpan(0,length),DateOnly.FromDateTime(modified.UtcDateTime),deadline.Token);
            var digest=Convert.ToHexString(SHA256.HashData(bytes.AsSpan(0,length)));
            deadline.Token.ThrowIfCancellationRequested();
            var semanticDigest=ComputeSemanticEvidenceSha256(parsed.Companies);
            deadline.Token.ThrowIfCancellationRequested();
            // Raw artifact digest is preserved independently of unique semantic evidence.
            // HTTP Last-Modified is artifact metadata, not verified publication time.
            return new(Source,"ODbL","CVM",modified,available,digest,parsed.Companies,
                parsed.RawRowCount,parsed.ExactDuplicateCount,semanticDigest);
        }
        catch(Exception ex) when(ex is HttpRequestException or IOException or OperationCanceledException)
        {
            // Caller cancel is not a transport or deadline failure. No raw exception escapes.
            ct.ThrowIfCancellationRequested();
            throw Unavailable(deadline.IsCancellationRequested
                ? CvmEvidenceFailureReason.Deadline : CvmEvidenceFailureReason.Transport);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static void ValidateFreshness(DateTimeOffset lastModified,DateTimeOffset observed)
    {
        if(lastModified==default||observed==default||lastModified>observed||
            observed-lastModified>TimeSpan.FromDays(7))
            throw Unavailable(CvmEvidenceFailureReason.Freshness);
    }

    // Only the six retained normalized fields in canonical CNPJ order. The
    // versioned semantic digest is NOT the source artifact hash or attestation.
    internal static string ComputeSemanticEvidenceSha256(IReadOnlyList<CvmCompanyRegistryEntry> companies)
    {
        var canonical=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_CVM_ISSUER_SEMANTIC_V1",
            Companies=companies.OrderBy(x=>x.Cnpj,StringComparer.Ordinal).Select(x=>new
            {
                x.Cnpj,x.CvmCode,x.Status,x.RegistrationDate,x.StatusStartDate,x.CancellationDate
            })
        });
        try { return Convert.ToHexString(SHA256.HashData(canonical)); }
        finally { CryptographicOperations.ZeroMemory(canonical); }
    }

    private static (IReadOnlyList<CvmCompanyRegistryEntry> Companies,int RawRowCount,int ExactDuplicateCount)
        Parse(ReadOnlySpan<byte> bytes,DateOnly artifactDate,
        CancellationToken ct)
    {
        int pos=0;
        var headers=ReadRow(bytes,ref pos,null,KnownColumns.Count);
        if(headers.Count!=headers.Distinct(StringComparer.Ordinal).Count()||
            headers.Any(x=>x is null||!KnownColumns.Contains(x))||
            Required.Any(x=>!headers.Contains(x,StringComparer.Ordinal)))throw Invalid(CvmEvidenceFailureReason.HeaderSchema);
        // Only required fields are materialized for data rows. Other columns
        // are syntax-checked and immediately discarded, including quoted PII.
        var keep=headers.Select(x=>Required.Contains(x,StringComparer.Ordinal)).ToArray();
        var indexes=Required.Select(x=>headers.IndexOf(x)).ToArray();
        // The map points only to unique six-field records; no retained duplicate.
        var byCnpj=new Dictionary<string,CvmCompanyRegistryEntry>(StringComparer.Ordinal);
        var seenCode=new HashSet<int>();
        int rawRowCount=0,exactDuplicateCount=0;
        while(pos<bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            if(rawRowCount==MaximumRows)throw Invalid(CvmEvidenceFailureReason.Limit);
            rawRowCount++;
            var row=ReadRow(bytes,ref pos,keep,headers.Count);
            if(row.Count!=headers.Count)throw InvalidSyntax(CvmCsvSyntaxDetail.MissingColumns);
            var cnpj=NormalizeCnpj(row[indexes[0]]!);
            var codeText=row[indexes[1]]!;
            if(codeText.Length is <1 or >7||codeText.Any(c=>c is <'0' or >'9')||
                !int.TryParse(codeText,NumberStyles.None,CultureInfo.InvariantCulture,out var code)||code<=0)
                throw Invalid(CvmEvidenceFailureReason.Identity);
            byCnpj.TryGetValue(cnpj,out var previous);
            var repeatedCode=seenCode.Contains(code);
            if(previous is not null||repeatedCode)
            {
                var reason=ClassifyDuplicate(previous,repeatedCode,row,indexes,cnpj,code,artifactDate);
                ct.ThrowIfCancellationRequested();
                // Only a valid exact semantic repeat of the same pair is idempotent.
                // Still scan every remaining raw row: any later failure rejects all.
                if(reason==CvmEvidenceFailureReason.DuplicateExact)
                {
                    exactDuplicateCount++;
                    continue;
                }
                throw Invalid(reason);
            }
            var entry=ReadEntry(row,indexes,cnpj,code,artifactDate);
            byCnpj.Add(cnpj,entry);
            seenCode.Add(code);
        }
        if(byCnpj.Count==0)throw InvalidSyntax(CvmCsvSyntaxDetail.NoData);
        return (Array.AsReadOnly(byCnpj.Values.OrderBy(x=>x.Cnpj,StringComparer.Ordinal).ToArray()),
            rawRowCount,exactDuplicateCount);
    }

    private static CvmEvidenceFailureReason ClassifyDuplicate(CvmCompanyRegistryEntry? previous,bool repeatedCode,
        List<string?> row,int[] indexes,string cnpj,int code,DateOnly artifactDate)
    {
        if(!repeatedCode)return CvmEvidenceFailureReason.DuplicateIdentity;
        if(previous is null)return CvmEvidenceFailureReason.DuplicateCode;
        if(previous.CvmCode!=code)return CvmEvidenceFailureReason.DuplicateCrossKey;
        try
        {
            var current=ReadEntry(row,indexes,cnpj,code,artifactDate);
            // Semantic equality of six retained fields, not byte equality of the
            // full source row or discarded contacts. Do not retain this repeat.
            return previous==current?CvmEvidenceFailureReason.DuplicateExact:CvmEvidenceFailureReason.DuplicatePairConflict;
        }
        catch(CvmEvidenceFormatException)
        {
            // Malformed repeated metadata cannot prove equality; retain rejection.
            return CvmEvidenceFailureReason.Duplicate;
        }
    }

    private static CvmCompanyRegistryEntry ReadEntry(List<string?> row,int[] indexes,string cnpj,int code,DateOnly artifactDate)
    {
        var status=row[indexes[2]]!;
        if(status.Length is <1 or >40||status!=status.Trim()||
            status.Any(c=>!(char.IsLetterOrDigit(c)||c is ' ' or '-' or '/' or '(' or ')' or '.')))
            throw Invalid(CvmEvidenceFailureReason.Status);
        var registered=Date(row[indexes[3]]!,artifactDate);
        var started=Date(row[indexes[4]]!,artifactDate);
        var cancelled=Date(row[indexes[5]]!,artifactDate);
        if(started<registered||cancelled<registered)throw Invalid(CvmEvidenceFailureReason.Date);
        return new(cnpj,code,status,registered,started,cancelled);
    }

    // Strict semicolon CSV, Latin-1 per reviewed fixture. Quoted delimiters,
    // doubled quotes and quoted CRLF supported. No discarded field is converted
    // to a string. Retained fields are bounded as well as the complete file.
    private static List<string?> ReadRow(ReadOnlySpan<byte> bytes,ref int pos,bool[]? keep,int maxColumns)
    {
        var result=new List<string?>();
        while(true)
        {
            if(result.Count>=maxColumns)throw keep is null?Invalid(CvmEvidenceFailureReason.HeaderSchema):InvalidSyntax(CvmCsvSyntaxDetail.ExcessColumns);
            var builder=keep is null||keep[result.Count] ? new StringBuilder():null;
            var quoted=pos<bytes.Length&&bytes[pos]=='"';
            if(quoted)pos++;
            int count=0;
            bool closed=!quoted;
            while(pos<bytes.Length)
            {
                var c=(char)bytes[pos];
                if(quoted&&c=='"')
                {
                    pos++;
                    if(pos<bytes.Length&&bytes[pos]=='"'){pos++;c='"';}
                    else {closed=true;break;}
                }
                else if(!quoted&&(c is ';' or '\r' or '\n'))break;
                else
                {
                    if(!quoted&&c=='"')throw InvalidSyntax(CvmCsvSyntaxDetail.UnexpectedQuote);
                    pos++;
                }
                if(++count>4096)throw Invalid(CvmEvidenceFailureReason.Limit);
                if(char.IsControl(c)&&!(quoted&&c is '\r' or '\n'))
                    throw InvalidSyntax(c switch
                    {
                        '\t'=>CvmCsvSyntaxDetail.Tab,
                        >= '\u0080' and <= '\u009f'=>CvmCsvSyntaxDetail.C1Control,
                        _=>CvmCsvSyntaxDetail.AsciiControl
                    });
                builder?.Append(c);
            }
            if(!closed)throw InvalidSyntax(CvmCsvSyntaxDetail.UnterminatedQuote);
            result.Add(builder?.ToString());
            if(pos==bytes.Length)return result;
            if(bytes[pos]==';'){pos++;continue;}
            if(bytes[pos]=='\r')
            {
                pos++;
                if(pos==bytes.Length||bytes[pos]!='\n')throw InvalidSyntax(CvmCsvSyntaxDetail.BareCr);
                pos++;return result;
            }
            if(bytes[pos]=='\n'){pos++;return result;}
            throw InvalidSyntax(CvmCsvSyntaxDetail.AfterQuote);
        }
    }

    private static DateOnly? Date(string value,DateOnly artifactDate)
    {
        if(value.Length==0)return null;
        if(!DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var date)||date>artifactDate||date.Year<1800)throw Invalid(CvmEvidenceFailureReason.Date);
        return date;
    }

    private static string NormalizeCnpj(string value)
    {
        string normalized;
        if(value.Length==18&&value[2]=='.'&&value[6]=='.'&&value[10]=='/'&&value[15]=='-')
            normalized=value.Replace(".","",StringComparison.Ordinal).Replace("/","",StringComparison.Ordinal)
                .Replace("-","",StringComparison.Ordinal);
        else if(value.Length==14)normalized=value;
        else throw Invalid(CvmEvidenceFailureReason.Identity);
        // Numeric CNPJ only until a separately reviewed alphanumeric format.
        if(normalized.Length!=14||normalized.Any(c=>c is <'0' or >'9')||
            normalized.All(c=>c==normalized[0]))throw Invalid(CvmEvidenceFailureReason.Identity);
        for(int digit=12;digit<14;digit++)
        {
            int sum=0;
            int weight=2;
            for(int i=digit-1;i>=0;i--)
            {
                sum+=(normalized[i]-'0')*weight;
                if(++weight>9)weight=2;
            }
            var remainder=sum%11;
            if(normalized[digit]-'0'!=(remainder<2?0:11-remainder))throw Invalid(CvmEvidenceFailureReason.Identity);
        }
        return normalized;
    }

    private static CvmEvidenceUnavailableException Unavailable(CvmEvidenceFailureReason reason)=>new(reason);
    private static CvmEvidenceFormatException Invalid(CvmEvidenceFailureReason reason)=>new(reason);
    private static CvmEvidenceFormatException InvalidSyntax(CvmCsvSyntaxDetail detail)=>new(CvmEvidenceFailureReason.CsvSyntax,detail);
    public void Dispose()=>http.Dispose();
}
