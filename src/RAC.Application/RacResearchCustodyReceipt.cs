using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Application;

// Technical processing by the inbox reader, not a human or independent agent verdict.
public sealed record RacResearchCustodyReceipt(Guid NoticeId,Guid NoticeCorrelationId,string Recipient,string NoticeSha256)
{
    public string Schema=>"RAC_RESEARCH_CUSTODY_RECEIPT_V1";
    public bool AutomatedRead=>true;
    public bool HumanReviewRequired=>true;
    public bool TradingAuthorized=>false;

    public static RacResearchCustodyReceipt FromNotice(RacAgentMessage message)
    {
        if(message.Kind!=RacMessageKind.CustodyNotice || message.Sender!="research-custody-monitor" ||
            !RacResearchCustodyNotice.Valid(message.Content,message.CreatedUtc))
            throw new ArgumentException("Invalid source notice.");
        var notice=JsonSerializer.Deserialize<RacResearchCustodyNotice>(message.Content)!;
        if(notice.BuildMessage(message.Recipient)!=message)throw new ArgumentException("Invalid source notice identity.");
        return new(message.Id,message.CorrelationId,message.Recipient,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message.Content))));
    }

    public static bool Valid(string? content,string recipient,Guid correlation)
    {
        if(content is null || content.Length>4096)return false;
        try
        {
            var receipt=JsonSerializer.Deserialize<RacResearchCustodyReceipt>(content);
            return receipt is not null && receipt.NoticeId!=Guid.Empty && receipt.NoticeCorrelationId==correlation &&
                correlation!=Guid.Empty && receipt.Recipient==recipient && recipient is ("ana" or "carlos") &&
                receipt.NoticeSha256 is {Length:64} && receipt.NoticeSha256.All(char.IsAsciiHexDigit) &&
                content==JsonSerializer.Serialize(receipt);
        }
        catch(JsonException){return false;}
    }

    public RacAgentMessage BuildMessage(DateTimeOffset processedUtc)
    {
        var content=JsonSerializer.Serialize(this);
        var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("RAC-CUSTODY-RECEIPT-V1\n"+content)).AsSpan(0,16));
        return RacAgentCommunication.Create("research-custody-reader",Recipient,RacMessageKind.CustodyReceipt,
            content,NoticeCorrelationId,processedUtc) with {Id=id};
    }
}